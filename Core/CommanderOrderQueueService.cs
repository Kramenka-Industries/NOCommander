using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The order queue (M11-A, D40/U15): a per-unit list of waypoints the unit drives through one after another. The
/// base game stores exactly one <see cref="UnitCommand.Command"/> per unit, so the sequence is mod-owned and only
/// the head of a queue is ever handed to the game; the next entry is applied when the unit reaches the current one
/// (or that entry times out).
///
/// <para>Server only (D2): the client sends a <c>QueueOrder</c> / <c>ClearOrders</c> intent with the unit ids and
/// the server owns the loop, which also means a host and a client get identical behaviour and a queue survives the
/// issuing player leaving. The queue is mirrored into <see cref="CommanderState.OrderQueues"/> so a client draws
/// the same markers and the same count on the selection card.</para>
///
/// <para>One destination write per unit is the invariant: <c>Units/CommanderMovePatches.cs</c> already observes
/// every applied destination on the server (<c>UnitCommand.ServerSetDestination</c>) and reports it here, so an
/// order the base game or the AI applies clears that unit's queue instead of fighting it. The order this service
/// issues itself is flagged while it is being applied and is not mistaken for a foreign order.</para>
/// </summary>
internal static class CommanderOrderQueueService
{
    private const float TickIntervalSeconds = 0.5f;

    /// <summary>How close to a waypoint a ground unit has to get before the next order is applied.</summary>
    private const float GroundArrivalToleranceMeters = 45f;

    /// <summary>Ships steer in arcs and are less precise, so their arrival radius is much wider.</summary>
    private const float ShipArrivalToleranceMeters = 160f;

    /// <summary>
    /// A queued entry that never arrives (blocked, unreachable, the unit was re-tasked) is dropped after this long
    /// so one bad waypoint cannot stall the rest of the queue.
    /// </summary>
    private const float OrderTimeoutSeconds = 240f;

    private sealed class QueuedOrder
    {
        internal byte Kind;
        internal GlobalPosition Position;

        /// <summary>When this entry was handed to the unit; 0 while it has not been applied yet.</summary>
        internal float AppliedAt;
    }

    private sealed class UnitQueue
    {
        internal FactionHQ? Hq;
        internal List<QueuedOrder> Orders = new();
    }

    private static readonly Dictionary<uint, UnitQueue> queues = new();
    private static readonly List<uint> staleScratch = new();
    private static readonly List<FactionHQ> changedHqScratch = new();
    private static readonly List<Unit> unitScratch = new();
    private static readonly List<CommanderMoveService.MoveTarget> targetScratch = new();
    private static float nextTickAt;

    /// <summary>
    /// The unit whose head order this service is applying right now. The destination patch reads it so an order
    /// this service issued does not look like a foreign order and clear its own queue.
    /// </summary>
    private static uint issuingForUnitId;

    internal static int QueueCount => queues.Count;

    /// <summary>
    /// Server: give a selection one move order (M11-A). A plain right-click <b>replaces</b> each unit's queue with
    /// this single order; Shift+right-click <b>appends</b> it behind what is already queued (D40/U15). The
    /// formation and the ground/water split are resolved here so the host and a client order the same way.
    /// </summary>
    internal static bool TryQueueMoveOrders(
        FactionHQ hq,
        IReadOnlyList<uint> unitIds,
        GlobalPosition groundDestination,
        bool hasGroundDestination,
        GlobalPosition waterDestination,
        bool hasWaterDestination,
        bool append,
        out string error)
    {
        if (hq == null || hq.faction == null)
        {
            error = "No faction.";
            return false;
        }

        unitScratch.Clear();
        for (int i = 0; i < unitIds.Count; i++)
        {
            uint unitId = unitIds[i];
            if (unitId == 0u || !new PersistentID { Id = unitId }.TryGetUnit(out Unit unit) || unit == null || unit.disabled)
            {
                continue;
            }

            if (!CommanderGameAccess.IsFriendlyUnit(unit, hq) || !CommanderGameAccess.ShouldAllowCommanderMove(unit, hq))
            {
                continue;
            }

            if (CommanderBuildOrderService.IsBuilderAssigned(unit) || CommanderDisbandService.IsDisbanding(unitId))
            {
                // A builder on a site or a unit driving to a depot keeps that order; a queued move would fight it.
                continue;
            }

            if (!unitScratch.Contains(unit))
            {
                unitScratch.Add(unit);
            }
        }

        if (unitScratch.Count == 0)
        {
            error = "No unit in the selection can take that order.";
            return false;
        }

        CommanderMoveService.ResolveMoveDestinations(
            hq,
            unitScratch,
            groundDestination,
            hasGroundDestination,
            waterDestination,
            hasWaterDestination,
            targetScratch);

        int queued = 0;
        for (int i = 0; i < targetScratch.Count; i++)
        {
            CommanderMoveService.MoveTarget target = targetScratch[i];
            if (QueueForUnit(hq, target.Unit, target.Destination, append))
            {
                queued++;
            }
        }

        if (queued == 0)
        {
            error = "No unit in the selection can take that order.";
            return false;
        }

        SyncState(hq);
        error = string.Empty;
        return true;
    }

    /// <summary>Server: STOP - drop every current and queued order of the listed units (M11-A).</summary>
    internal static bool TryClearOrders(FactionHQ hq, IReadOnlyList<uint> unitIds, out string error)
    {
        bool changed = false;
        for (int i = 0; i < unitIds.Count; i++)
        {
            uint unitId = unitIds[i];
            if (unitId == 0u
                || !new PersistentID { Id = unitId }.TryGetUnit(out Unit unit)
                || unit == null
                || !CommanderGameAccess.IsFriendlyUnit(unit, hq))
            {
                continue;
            }

            if (queues.Remove(unitId))
            {
                changed = true;
            }
        }

        if (changed)
        {
            SyncState(hq);
        }

        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Called by the destination patch whenever the server applies a destination to a unit. A destination this
    /// service did not issue itself means somebody else took the unit (the base game AI, a build order, a disband
    /// drive), so its Commander queue is dropped instead of being resumed behind their back.
    /// </summary>
    internal static void NotifyDestinationApplied(Unit unit, GlobalPosition destination, Player? player)
    {
        if (unit == null)
        {
            return;
        }

        uint unitId = unit.persistentID.Id;
        if (unitId == 0u || unitId == issuingForUnitId)
        {
            return;
        }

        if (!queues.TryGetValue(unitId, out UnitQueue? queue))
        {
            return;
        }

        // Re-applying the waypoint the unit is already driving to (the ROAD toggle does exactly that) is not a
        // foreign order, so the rest of the plan survives.
        if (queue.Orders.Count > 0 && CommanderGameAccess.ApproximatelyEqual(queue.Orders[0].Position, destination, 5f))
        {
            return;
        }

        queues.Remove(unitId);
        if (queue.Hq != null)
        {
            SyncState(queue.Hq);
        }
    }

    /// <summary>How many orders are queued for a unit, read from the synced state so a client sees the same count.</summary>
    internal static int QueuedCount(uint unitId)
    {
        CommanderState? state = CommanderStateService.LocalState;
        return state != null ? state.QueuedOrderCount(unitId) : 0;
    }

    /// <summary>The queued waypoints of a unit, in order, read from the synced state (markers, selection card).</summary>
    internal static void CopyQueuedWaypoints(uint unitId, List<GlobalPosition> into)
    {
        into.Clear();
        CommanderState? state = CommanderStateService.LocalState;
        if (state == null)
        {
            return;
        }

        for (int i = 0; i < state.OrderQueues.Count; i++)
        {
            CommanderOrderQueueEntry entry = state.OrderQueues[i];
            if (entry.UnitId == unitId)
            {
                into.Add(new GlobalPosition { x = entry.X, y = entry.Y, z = entry.Z });
            }
        }
    }

    internal static void Tick()
    {
        if (Time.unscaledTime < nextTickAt)
        {
            return;
        }

        nextTickAt = Time.unscaledTime + TickIntervalSeconds;

        if (queues.Count == 0)
        {
            return;
        }

        staleScratch.Clear();
        changedHqScratch.Clear();
        foreach (KeyValuePair<uint, UnitQueue> pair in queues)
        {
            UnitQueue queue = pair.Value;
            if (queue.Hq == null || queue.Hq.faction == null || queue.Orders.Count == 0)
            {
                staleScratch.Add(pair.Key);
                continue;
            }

            if (!new PersistentID { Id = pair.Key }.TryGetUnit(out Unit unit)
                || unit == null
                || unit.disabled
                || !CommanderGameAccess.ShouldAllowCommanderMove(unit, queue.Hq))
            {
                staleScratch.Add(pair.Key);
                continue;
            }

            bool advanced = Advance(queue, unit, out bool headConsumed);
            if (!advanced)
            {
                staleScratch.Add(pair.Key);
            }
            else if (headConsumed && queue.Hq != null && !changedHqScratch.Contains(queue.Hq))
            {
                // A finished waypoint changes what the markers should show, so the snapshot goes out again.
                changedHqScratch.Add(queue.Hq);
            }
        }

        for (int i = 0; i < staleScratch.Count; i++)
        {
            uint unitId = staleScratch[i];
            if (queues.TryGetValue(unitId, out UnitQueue? queue) && queue.Hq != null && !changedHqScratch.Contains(queue.Hq))
            {
                changedHqScratch.Add(queue.Hq);
            }

            queues.Remove(unitId);
        }

        for (int i = 0; i < changedHqScratch.Count; i++)
        {
            SyncState(changedHqScratch[i]);
        }
    }

    /// <summary>
    /// Advances one unit's queue by one entry at most: applies the head when it has not been handed over yet, pops
    /// it on arrival or timeout and applies the next. Returns false when the unit has no orders left.
    /// </summary>
    private static bool Advance(UnitQueue queue, Unit unit, out bool headConsumed)
    {
        headConsumed = false;
        QueuedOrder head = queue.Orders[0];
        if (head.AppliedAt <= 0f)
        {
            ApplyHead(queue, unit);
            return true;
        }

        float tolerance = unit is Ship ? ShipArrivalToleranceMeters : GroundArrivalToleranceMeters;
        float distance = CommanderGameAccess.HorizontalDistance(unit.transform.position, head.Position.ToLocalPosition());
        bool arrived = distance <= tolerance;
        bool timedOut = Time.unscaledTime - head.AppliedAt > OrderTimeoutSeconds;
        if (!arrived && !timedOut)
        {
            return true;
        }

        if (timedOut && !arrived)
        {
            CommanderPlugin.Log.LogInfo(
                $"Commander order queue: {CommanderGameAccess.GetUnitLabel(unit)} did not reach a queued waypoint in "
                + $"{OrderTimeoutSeconds:0} s; skipping it.");
        }

        queue.Orders.RemoveAt(0);
        headConsumed = true;
        if (queue.Orders.Count == 0)
        {
            return false;
        }

        ApplyHead(queue, unit);
        return true;
    }

    private static void ApplyHead(UnitQueue queue, Unit unit)
    {
        QueuedOrder head = queue.Orders[0];
        uint unitId = unit.persistentID.Id;
        CommanderGameAccess.SetUnitHoldPosition(unit, false);
        issuingForUnitId = unitId;
        bool applied;
        try
        {
            applied = CommanderGameAccess.TrySetDestination(unit, head.Position);
        }
        finally
        {
            issuingForUnitId = 0u;
        }

        // A failed apply (no unit command yet) is retried on the next tick instead of being counted as issued.
        head.AppliedAt = applied ? Time.unscaledTime : 0f;
    }

    private static bool QueueForUnit(FactionHQ hq, Unit unit, GlobalPosition destination, bool append)
    {
        uint unitId = unit.persistentID.Id;
        if (unitId == 0u)
        {
            return false;
        }

        if (!queues.TryGetValue(unitId, out UnitQueue? queue))
        {
            queue = new UnitQueue { Hq = hq };
            queues[unitId] = queue;
        }

        queue.Hq = hq;
        if (!append)
        {
            queue.Orders.Clear();
        }
        else if (queue.Orders.Count >= CommanderState.MaxOrdersPerUnit)
        {
            return false;
        }

        queue.Orders.Add(new QueuedOrder
        {
            Kind = (byte)CommanderOrderKind.Move,
            Position = destination,
        });

        // The head is handed to the game at once when the unit has nothing in flight; a later entry waits until the
        // earlier one arrives, so a unit never gets its destination rewritten under it.
        if (queue.Orders.Count == 1 || queue.Orders[0].AppliedAt <= 0f)
        {
            ApplyHead(queue, unit);
        }

        return true;
    }

    internal static void ResetSession()
    {
        queues.Clear();
        staleScratch.Clear();
        changedHqScratch.Clear();
        unitScratch.Clear();
        targetScratch.Clear();
        issuingForUnitId = 0u;
        nextTickAt = 0f;
    }

    /// <summary>Mirrors this faction's queues into the synced state so clients draw the same markers (M11-A).</summary>
    private static void SyncState(FactionHQ? hq)
    {
        if (hq == null || !CommanderStateService.TryGetState(hq, out CommanderState state))
        {
            return;
        }

        state.OrderQueues.Clear();
        foreach (KeyValuePair<uint, UnitQueue> pair in queues)
        {
            UnitQueue queue = pair.Value;
            if (!ReferenceEquals(queue.Hq, hq))
            {
                continue;
            }

            for (int i = 0; i < queue.Orders.Count; i++)
            {
                QueuedOrder order = queue.Orders[i];
                if (state.OrderQueues.Count >= CommanderState.MaxOrderQueueEntries)
                {
                    break;
                }

                state.OrderQueues.Add(new CommanderOrderQueueEntry
                {
                    UnitId = pair.Key,
                    Kind = order.Kind,
                    X = order.Position.x,
                    Y = order.Position.y,
                    Z = order.Position.z,
                });
            }
        }

        state.Revision++;
        CommanderStateService.NotifyChanged(hq);
    }
}
