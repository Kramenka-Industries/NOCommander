using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Disband and recycle (D16, D35, D36): the order is given from the selection bar anywhere, the unit then drives
/// to the nearest friendly depot under its own power, and is recycled on arrival for half of the price actually
/// paid for it, freeing its cap slot. Dying on the way pays nothing. That makes the depot part of the loop in
/// both directions - it dispenses produced units and recycles disbanded ones.
/// The trip is real: the order is a normal move order, so the player can watch it happen, and if the unit is
/// retasked (a new destination) the disband is cancelled rather than silently continuing.
///
/// <para>Since M11-G the same button also destroys: a fast second click marks the unit for destruction, which is
/// applied after a <see cref="DestroyGraceSeconds"/> grace period with no refund. Any other order given to the unit
/// (or a click that cancels it) drops the pending destruction, so the hard-delete half of the button cannot be a
/// misclick. Both the disband drive and the pending destruction are mirrored into
/// <see cref="CommanderState.PendingRemovals"/> so the card shows `CANCEL` for either (and the destroy countdown) on
/// host and client alike.</para>
/// Server only.
/// </summary>
internal static class CommanderDisbandService
{
    private const float TickIntervalSeconds = 0.25f;

    /// <summary>How close to the depot a unit has to get to be recycled: a wide apron, not the depot interior.</summary>
    private const float ArrivalToleranceMeters = 60f;

    /// <summary>
    /// How close a ship has to get to the sea spawn point to be recycled (M7 remainder): ships steer in arcs and
    /// come to a stop inside <c>ship.maxRadius + 100</c> m of their destination, so the ship apron is much wider
    /// than a depot's (60 m).
    /// </summary>
    private const float ShipArrivalToleranceMeters = 400f;

    /// <summary>How far in front of the gate the destination sits (the base game clears a depot past 25 m).</summary>
    private const float GateOffsetMeters = 30f;

    private const float CancelToleranceMeters = 60f;

    /// <summary>
    /// How far from the ordered point the unit's command may drift before the disband is read as cancelled by a new
    /// order. Ships get the wider window because their steering snaps waypoints to navigable water
    /// (<c>ShipAI.SetDestination</c> -> <c>PathfindingAgent.GetWaterPosition</c>).
    /// </summary>
    private const float ShipCancelToleranceMeters = 400f;

    /// <summary>Grace period of the outright destroy (M11-G, D41): the window in which another order cancels it.</summary>
    private const float DestroyGraceSeconds = 5f;

    private sealed class Order
    {
        internal FactionHQ? Hq;
        internal uint UnitId;

        /// <summary>The land depot the unit is driving to; null for a ship (it sails to the sea spawn point).</summary>
        internal VehicleDepot? Depot;
        internal GlobalPosition Destination;

        /// <summary>How close to the arrival point counts as arrived (a depot apron, or the sea spawn point).</summary>
        internal float ArrivalTolerance = ArrivalToleranceMeters;

        internal float CancelTolerance = CancelToleranceMeters;
        internal float Paid;
        internal string Label = string.Empty;
    }

    private sealed class PendingDestroy
    {
        internal FactionHQ? Hq;
        internal uint UnitId;
        internal float DestroyAt;
        internal string Label = string.Empty;
    }

    private static readonly List<Order> orders = new();
    private static readonly List<PendingDestroy> destroys = new();
    private static float nextTickAt;

    internal static int PendingCount => orders.Count;

    /// <summary>Server: order a Commander-owned unit to drive to a friendly depot and be recycled there.</summary>
    internal static bool TryOrder(FactionHQ hq, uint unitId, out string error)
    {
        if (hq == null || unitId == 0u)
        {
            error = "No unit selected.";
            return false;
        }

        if (!CommanderOwnershipService.TryGetOwner(unitId, out FactionHQ owner) || !ReferenceEquals(owner, hq))
        {
            error = "That unit is not yours to disband.";
            return false;
        }

        if (!new PersistentID { Id = unitId }.TryGetUnit(out Unit unit) || unit == null || unit.disabled)
        {
            error = "That unit is not available.";
            return false;
        }

        if (unit is Ship)
        {
            // Ships have no land depot to reach: the naval mirror of the depot apron is the faction's sea spawn
            // point, the water point launches enter the map from (D9, D29). The ship sails back there and is
            // recycled on arrival for the same 50% of what was paid for it (M7 remainder, D16).
            return TryOrderShip(hq, unitId, unit, out error);
        }

        if (unit is not GroundVehicle || CommanderGameAccess.GetUnitCommand(unit) == null)
        {
            error = "Only ground vehicles and ships can be sent back to be recycled.";
            return false;
        }

        VehicleDepot? depot = FindNearestFriendlyDepot(hq, unit.transform.position);
        if (depot == null)
        {
            error = "No friendly depot to recycle at.";
            return false;
        }

        // Send it to the apron in front of the gate, not into the depot: the pathfinder cannot reliably park a
        // vehicle inside the building, and a unit recycled inside blocks the exit for the next spawn.
        Vector3 gatePosition = CommanderGameAccess.GetDepotGatePosition(depot, GateOffsetMeters);
        GlobalPosition destination = gatePosition.ToGlobalPosition();
        if (!CommanderGameAccess.TrySetDestination(unit, destination))
        {
            error = "The unit cannot be ordered there.";
            return false;
        }

        // A disband drive is a different command than the destroy, and any command cancels the grace period.
        CancelDestroy(unitId);

        float paid = PaidFor(hq, unitId);
        orders.RemoveAll(order => order.UnitId == unitId);
        orders.Add(new Order
        {
            Hq = hq,
            UnitId = unitId,
            Depot = depot,
            Destination = destination,
            Paid = paid,
            Label = CommanderGameAccess.GetUnitLabel(unit),
        });

        SyncState(hq);
        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Server: order a Commander-owned ship to sail back to the faction's sea spawn point and be recycled there
    /// (M7 remainder). There is no land depot a ship can drive to and the base game has no naval depot either, so
    /// the mod's own sea spawn point (where launches enter the map, D9/D29) is the naval depot: the ship sails back
    /// to it and is recycled on arrival for the same 50% of the price paid (D16, D35).
    /// </summary>
    private static bool TryOrderShip(FactionHQ hq, uint unitId, Unit unit, out string error)
    {
        if (CommanderGameAccess.GetUnitCommand(unit) == null)
        {
            error = "The ship cannot be ordered to sail.";
            return false;
        }

        if (!CommanderNavalService.EnsureSeaSpawnPoint(hq, out GlobalPosition spawnPoint))
        {
            error = "No sea spawn point on this map to recycle the ship at.";
            return false;
        }

        // The ship's steering works on the sea surface (y = 0, D29 float height notes), so the destination is
        // flattened to it exactly as the naval launch's move order is.
        var destination = new GlobalPosition(spawnPoint.x, 0f, spawnPoint.z);

        // A holding ship (STOP / HOLD sets ship.holdPosition) ignores a bare destination, so the hold is released
        // first - the order queue does the same when it applies a head order.
        CommanderGameAccess.SetUnitHoldPosition(unit, false);
        if (!CommanderGameAccess.TrySetDestination(unit, destination))
        {
            error = "The ship cannot be ordered there.";
            return false;
        }

        CancelDestroy(unitId);

        float paid = PaidFor(hq, unitId);
        orders.RemoveAll(order => order.UnitId == unitId);
        orders.Add(new Order
        {
            Hq = hq,
            UnitId = unitId,
            Depot = null,
            Destination = destination,
            ArrivalTolerance = ShipArrivalToleranceMeters,
            CancelTolerance = ShipCancelToleranceMeters,
            Paid = paid,
            Label = CommanderGameAccess.GetUnitLabel(unit),
        });

        SyncState(hq);
        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Server: pull a unit back out of its disband drive (the card's CANCEL while it is disbanding, or any other
    /// order the player gives it - owner report after M11-G: "a unit in disband command should allow other commands
    /// to override the disband"). The unit stops where it is and nothing is refunded because nothing was.
    /// </summary>
    internal static bool TryCancelDisband(FactionHQ hq, uint unitId, out string error)
    {
        bool had = CancelDisband(unitId);
        if (!had)
        {
            error = "That unit is not on its way to be recycled.";
            return false;
        }

        if (new PersistentID { Id = unitId }.TryGetUnit(out Unit unit) && unit != null && !unit.disabled)
        {
            CommanderGameAccess.SetUnitHoldPosition(unit, false);
            CommanderGameAccess.GetUnitCommand(unit)?.SetDestination(unit.transform.GlobalPosition(), false);
        }

        SyncState(hq);
        CommanderDepotService.SetStatus("Disband cancelled.");
        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Drops a unit's disband drive without touching it: the order queue calls this so a new player order takes
    /// over instead of being refused (owner report after M11-G). Returns true when there was one.
    /// </summary>
    internal static bool CancelDisband(uint unitId)
    {
        for (int i = 0; i < orders.Count; i++)
        {
            if (orders[i].UnitId != unitId)
            {
                continue;
            }

            FactionHQ? hq = orders[i].Hq;
            orders.RemoveAt(i);
            SyncState(hq);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Server: mark a Commander-owned unit for outright destruction (M11-G, D41 - the second half of the merged
    /// DISBAND/DEL cell). It dies after <see cref="DestroyGraceSeconds"/> unless another order or a cancel arrives
    /// first, and nothing is refunded.
    /// </summary>
    internal static bool TryMarkForDestroy(FactionHQ hq, uint unitId, out string error)
    {
        if (hq == null || unitId == 0u)
        {
            error = "No unit selected.";
            return false;
        }

        if (!CommanderOwnershipService.TryGetOwner(unitId, out FactionHQ owner) || !ReferenceEquals(owner, hq))
        {
            error = "That unit is not yours to delete.";
            return false;
        }

        if (!new PersistentID { Id = unitId }.TryGetUnit(out Unit unit) || unit == null || unit.disabled)
        {
            error = "That unit is not available.";
            return false;
        }

        // A unit on its way to a depot stops being recycled and is simply destroyed instead.
        orders.RemoveAll(order => order.UnitId == unitId);
        destroys.RemoveAll(pending => pending.UnitId == unitId);
        destroys.Add(new PendingDestroy
        {
            Hq = hq,
            UnitId = unitId,
            DestroyAt = Time.unscaledTime + DestroyGraceSeconds,
            Label = CommanderGameAccess.GetUnitLabel(unit),
        });

        SyncState(hq);
        CommanderDepotService.SetStatus($"{CommanderGameAccess.GetUnitLabel(unit)} will be destroyed in {DestroyGraceSeconds:0} s - another order cancels it.");
        error = string.Empty;
        return true;
    }

    /// <summary>Server: cancel a pending destruction (the card's second click, or any other order given to the unit).</summary>
    internal static bool TryCancelDestroy(FactionHQ hq, uint unitId, out string error)
    {
        bool had = CancelDestroy(unitId);
        if (had && hq != null)
        {
            SyncState(hq);
        }

        error = had ? string.Empty : "Nothing is pending for that unit.";
        return had;
    }

    /// <summary>
    /// Drops the pending destruction of a unit, silently: the order queue, STOP and the disband drive all call this
    /// because giving a unit another command cancels the destroy (D41). Returns true when there was one.
    /// </summary>
    internal static bool CancelDestroy(uint unitId)
    {
        for (int i = 0; i < destroys.Count; i++)
        {
            if (destroys[i].UnitId != unitId)
            {
                continue;
            }

            FactionHQ? hq = destroys[i].Hq;
            destroys.RemoveAt(i);
            SyncState(hq);
            return true;
        }

        return false;
    }

    /// <summary>Server tick: recycles units that reached their depot and drops orders whose unit is gone or retasked.</summary>
    internal static void Tick()
    {
        if ((orders.Count == 0 && destroys.Count == 0) || Time.unscaledTime < nextTickAt)
        {
            return;
        }

        nextTickAt = Time.unscaledTime + TickIntervalSeconds;

        TickDestroys();

        for (int i = orders.Count - 1; i >= 0; i--)
        {
            Order order = orders[i];
            if (order.Hq == null)
            {
                orders.RemoveAt(i);
                continue;
            }

            if (!new PersistentID { Id = order.UnitId }.TryGetUnit(out Unit unit) || unit == null || unit.disabled)
            {
                // It died or was removed on the way: nothing is refunded (D16).
                orders.RemoveAt(i);
                SyncState(order.Hq);
                continue;
            }

            // The ground arrival point is the depot itself (the wide apron around it); a ship's is the sea spawn
            // point it was ordered to.
            Vector3 arrivalPoint = order.Depot != null
                ? CommanderGameAccess.GetDepotSpawnPosition(order.Depot)
                : order.Destination.ToLocalPosition();
            if (CommanderGameAccess.HorizontalDistance(unit.transform.position, arrivalPoint) <= order.ArrivalTolerance)
            {
                Recycle(order, unit);
                orders.RemoveAt(i);
                SyncState(order.Hq);
                continue;
            }

            // A new order (or the AI taking it back) cancels the disband instead of silently dragging the unit on.
            if (CommanderGameAccess.TryGetCurrentCommandPosition(unit, out GlobalPosition current)
                && !CommanderGameAccess.ApproximatelyEqual(current, order.Destination, order.CancelTolerance))
            {
                orders.RemoveAt(i);
                SyncState(order.Hq);
            }
        }
    }

    /// <summary>Applies the destroy grace period (M11-G): destroyed when it runs out, dropped when the unit is gone.</summary>
    private static void TickDestroys()
    {
        for (int i = destroys.Count - 1; i >= 0; i--)
        {
            PendingDestroy pending = destroys[i];
            if (pending.Hq == null)
            {
                destroys.RemoveAt(i);
                continue;
            }

            if (!new PersistentID { Id = pending.UnitId }.TryGetUnit(out Unit unit) || unit == null || unit.disabled)
            {
                FactionHQ? hq = pending.Hq;
                destroys.RemoveAt(i);
                SyncState(hq);
                continue;
            }

            if (Time.unscaledTime < pending.DestroyAt)
            {
                SyncState(pending.Hq);
                continue;
            }

            destroys.RemoveAt(i);
            DestroyUnit(pending, unit);
        }
    }

    private static void DestroyUnit(PendingDestroy pending, Unit unit)
    {
        // Unregister first: that frees the cap slot and stops the unit earning kill income (D5, D25). Nothing is
        // refunded - the destroy is the no-refund half of the button (D16, D41).
        CommanderOwnershipService.Unregister(pending.UnitId);
        CommanderOrderQueueService.Forget(pending.UnitId);

        if (!TryDespawn(unit))
        {
            unit.DisableUnit();
        }

        CommanderDepotService.SetStatus($"{pending.Label} destroyed.");
        SyncState(pending.Hq);
    }

    /// <summary>
    /// Mirrors the units on their way out of one faction into the synced state: the disband drives and the pending
    /// destructions, the latter with the grace left to run (M11-G).
    /// </summary>
    private static void SyncState(FactionHQ? hq)
    {
        if (hq == null || !CommanderStateService.TryGetState(hq, out CommanderState state))
        {
            return;
        }

        state.PendingRemovals.Clear();
        for (int i = 0; i < orders.Count; i++)
        {
            Order order = orders[i];
            if (!ReferenceEquals(order.Hq, hq))
            {
                continue;
            }

            if (state.PendingRemovals.Count >= CommanderState.MaxPendingRemovals)
            {
                break;
            }

            state.PendingRemovals.Add(new CommanderPendingRemovalEntry
            {
                UnitId = order.UnitId,
                Kind = CommanderPendingRemovalKind.Disband,
                SecondsRemaining = 0f,
            });
        }

        for (int i = 0; i < destroys.Count; i++)
        {
            PendingDestroy pending = destroys[i];
            if (!ReferenceEquals(pending.Hq, hq) || state.PendingRemovals.Count >= CommanderState.MaxPendingRemovals)
            {
                continue;
            }

            state.PendingRemovals.Add(new CommanderPendingRemovalEntry
            {
                UnitId = pending.UnitId,
                Kind = CommanderPendingRemovalKind.Destroy,
                SecondsRemaining = Mathf.Max(0f, pending.DestroyAt - Time.unscaledTime),
            });
        }

        state.Revision++;
        CommanderStateService.NotifyChanged(hq);
    }

    internal static void ResetSession()
    {
        orders.Clear();
        destroys.Clear();
        nextTickAt = 0f;
    }

    private static void Recycle(Order order, Unit unit)
    {
        // Unregister first: that is what frees the cap slot and stops the unit earning kill income (D5, D25).
        CommanderOwnershipService.Unregister(order.UnitId);

        float refund = Mathf.Max(0f, order.Paid) * Mathf.Clamp01(CommanderSettings.DisbandRefundPercent);
        if (refund > 0f && CommanderStateService.TryGetState(order.Hq!, out CommanderState state))
        {
            CommanderEconomyService.Credit(order.Hq!, state, refund, $"disband: {order.Label} (50%)");
        }

        // Despawn the unit outright instead of disabling it: Unit.DisableUnit makes GroundVehicle.WreckAndRemove
        // leave a wreck (and an obstacle in the battlefield grid) exactly where a depot exits, which would block
        // the next spawn. A recycled unit is off the map and should not leave anything behind.
        if (!TryDespawn(unit))
        {
            unit.DisableUnit();
        }

        CommanderPlugin.Log.LogInfo(
            $"Commander disband: {order.Label} recycled for {refund:0.#} (paid {order.Paid:0.#}).");
        CommanderDepotService.SetStatus($"{order.Label} recycled for {refund:0.#}.");
    }

    /// <summary>
    /// Removes a spawned unit through Mirage's own despawn path, which destroys the game object at once. Running
    /// <c>Unit.OnDestroy</c> is what takes it out of the faction unit list and the unit registry, and because the
    /// object is gone, <c>GroundVehicle.WreckAndRemove</c> is cancelled before it can instantiate a wreck.
    /// </summary>
    private static bool TryDespawn(Unit unit)
    {
        if (unit == null || unit.Identity == null)
        {
            return false;
        }

        NetworkManagerNuclearOption? manager = NetworkManagerNuclearOption.i;
        if (manager?.ServerObjectManager == null)
        {
            return false;
        }

        manager.ServerObjectManager.Destroy(unit.Identity, !unit.Identity.IsSceneObject);
        return true;
    }

    private static float PaidFor(FactionHQ hq, uint unitId)
    {
        if (!CommanderStateService.TryGetState(hq, out CommanderState state))
        {
            return 0f;
        }

        for (int i = 0; i < state.OwnedUnits.Count; i++)
        {
            if (state.OwnedUnits[i].UnitId == unitId)
            {
                return state.OwnedUnits[i].Paid;
            }
        }

        return 0f;
    }

    /// <summary>The closest non-disabled depot owned by this faction.</summary>
    internal static VehicleDepot? FindNearestFriendlyDepot(FactionHQ hq, Vector3 from)
    {
        VehicleDepot[] depots = Object.FindObjectsByType<VehicleDepot>(FindObjectsSortMode.None);
        VehicleDepot? best = null;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < depots.Length; i++)
        {
            VehicleDepot depot = depots[i];
            if (depot == null || depot.Disabled)
            {
                continue;
            }

            Unit? owner = CommanderGameAccess.GetDepotOwner(depot);
            if (owner == null || !CommanderGameAccess.IsFriendlyUnit(owner, hq))
            {
                continue;
            }

            float distance = CommanderGameAccess.HorizontalDistance(from, CommanderGameAccess.GetDepotSpawnPosition(depot));
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = depot;
            }
        }

        return best;
    }
}
