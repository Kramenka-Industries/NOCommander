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

        /// <summary>Area radius in metres for a FIRE POS order; 0 for a point order.</summary>
        internal float Radius;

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

    /// <summary>
    /// The road setting a MOVE FAST order overrode, per unit id: the queue restores it when the order finishes.
    /// </summary>
    private static readonly Dictionary<uint, bool> pathOverrides = new();

    /// <summary>Default radius of a FIRE POS area when the caller does not give one.</summary>
    private const float DefaultFirePosRadiusMeters = 80f;
    private static float nextTickAt;

    /// <summary>
    /// The unit whose head order this service is applying right now. The destination patch reads it so an order
    /// this service issued does not look like a foreign order and clear its own queue.
    /// </summary>
    private static uint issuingForUnitId;

    internal static int QueueCount => queues.Count;

    /// <summary>
    /// Server: give a selection one order (M11-A move, M11-B attack / fire pos / move fast). A plain click
    /// <b>replaces</b> each unit's queue with this single order, Shift+click <b>appends</b> it behind what is
    /// already queued (D40/U15). The formation and the ground/water split are resolved here so the host and a
    /// client order the same way.
    /// </summary>
    internal static bool TryQueueOrders(
        FactionHQ hq,
        IReadOnlyList<uint> unitIds,
        CommanderOrderKind kind,
        GlobalPosition groundDestination,
        bool hasGroundDestination,
        GlobalPosition waterDestination,
        bool hasWaterDestination,
        float radius,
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

            if (!AcceptsKind(unit, kind, hasGroundDestination, hasWaterDestination))
            {
                continue;
            }

            if (CommanderBuildOrderService.IsBuilderAssigned(unit) || CommanderDisbandService.IsDisbanding(unitId))
            {
                // A builder on a site or a unit driving to a depot keeps that order; a queued order would fight it.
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

        float orderRadius = kind == CommanderOrderKind.FirePos
            ? Mathf.Clamp(radius > 0f ? radius : DefaultFirePosRadiusMeters, 1f, CommanderState.MaxOrderAreaRadius)
            : 0f;

        int queued = 0;
        for (int i = 0; i < targetScratch.Count; i++)
        {
            CommanderMoveService.MoveTarget target = targetScratch[i];
            if (QueueForUnit(hq, target.Unit, kind, target.Destination, orderRadius, append))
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

    /// <summary>
    /// Whether a unit can take an order of this kind: ATTACK and FIRE POS are ground orders (ships have no ground
    /// weapons), MOVE FAST is a road order (ships do not drive), MOVE works for both as long as there is a point of
    /// their kind.
    /// </summary>
    private static bool AcceptsKind(Unit unit, CommanderOrderKind kind, bool hasGround, bool hasWater)
    {
        return kind switch
        {
            CommanderOrderKind.Move => unit is Ship ? hasWater : hasGround,
            CommanderOrderKind.Attack or CommanderOrderKind.FirePos => unit is GroundVehicle && hasGround,
            CommanderOrderKind.MoveFast => unit is GroundVehicle && hasGround,
            _ => false,
        };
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
                RestorePathOverride(unitId);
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
        RestorePathOverride(unitId);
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

    /// <summary>One queued waypoint as the HUD reads it: where it is, what kind of order it is and an area radius.</summary>
    internal struct QueuedWaypoint
    {
        internal GlobalPosition Position;
        internal byte Kind;
        internal float Radius;
    }

    /// <summary>The queued waypoints of a unit, in order, read from the synced state (markers, selection card).</summary>
    internal static void CopyQueuedWaypoints(uint unitId, List<QueuedWaypoint> into)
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
                into.Add(new QueuedWaypoint
                {
                    Position = new GlobalPosition { x = entry.X, y = entry.Y, z = entry.Z },
                    Kind = entry.Kind,
                    Radius = entry.Radius,
                });
            }
        }
    }

    /// <summary>The kind of a unit's leading queued order, or 0 when it has none (selection card readout).</summary>
    internal static byte HeadOrderKind(uint unitId)
    {
        CommanderState? state = CommanderStateService.LocalState;
        if (state == null)
        {
            return 0;
        }

        for (int i = 0; i < state.OrderQueues.Count; i++)
        {
            if (state.OrderQueues[i].UnitId == unitId)
            {
                return state.OrderQueues[i].Kind;
            }
        }

        return 0;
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
            RestorePathOverride(unitId);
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
        if (head.Kind == (byte)CommanderOrderKind.FirePos && head.Radius > 0f)
        {
            // A designated area is reached when the unit is inside the circle, not when it touches the centre.
            tolerance = Mathf.Max(tolerance, head.Radius);
        }

        float distance = CommanderGameAccess.HorizontalDistance(unit.transform.position, head.Position.ToLocalPosition());
        bool arrived = distance <= tolerance;
        bool timedOut = Time.unscaledTime - head.AppliedAt > OrderTimeoutSeconds;
        if (!arrived && !timedOut)
        {
            return true;
        }

        if (!arrived)
        {
            CommanderPlugin.Log.LogInfo(
                $"Commander order queue: {CommanderGameAccess.GetUnitLabel(unit)} did not reach a queued "
                + $"{OrderKindLabel(head.Kind)} order in {OrderTimeoutSeconds:0} s; skipping it.");
        }
        else
        {
            ApplyArrival(unit, head);
        }

        RestorePathOverride(unit.persistentID.Id);
        queue.Orders.RemoveAt(0);
        headConsumed = true;
        if (queue.Orders.Count == 0)
        {
            return false;
        }

        ApplyHead(queue, unit);
        return true;
    }

    /// <summary>
    /// What the unit does when it reaches a waypoint (M11-B): an ATTACK or FIRE POS order ends with the unit
    /// holding its ground and fighting from there, while a plain MOVE simply stops (the base game already leaves
    /// the unit stationary at its destination). The hold is released by the next order the queue applies.
    /// </summary>
    private static void ApplyArrival(Unit unit, QueuedOrder order)
    {
        switch ((CommanderOrderKind)order.Kind)
        {
            case CommanderOrderKind.Attack:
            case CommanderOrderKind.FirePos:
                CommanderGameAccess.SetUnitHoldPosition(unit, true);

                // Stopping the unit re-applies a destination at its own position; that is this service acting, not
                // somebody else taking the unit, so the foreign-order guard is told to ignore it.
                uint unitId = unit.persistentID.Id;
                issuingForUnitId = unitId;
                try
                {
                    CommanderGameAccess.GetUnitCommand(unit)?.SetDestination(unit.transform.GlobalPosition(), false);
                }
                finally
                {
                    issuingForUnitId = 0u;
                }

                break;
        }
    }

    /// <summary>A short name for an order kind, for status and log lines.</summary>
    internal static string OrderKindLabel(byte kind)
    {
        return kind switch
        {
            (byte)CommanderOrderKind.Move => "MOVE",
            (byte)CommanderOrderKind.Attack => "ATTACK",
            (byte)CommanderOrderKind.FirePos => "FIRE POS",
            (byte)CommanderOrderKind.MoveFast => "MOVE FAST",
            _ => "MOVE",
        };
    }

    private static void ApplyHead(UnitQueue queue, Unit unit)
    {
        QueuedOrder head = queue.Orders[0];
        uint unitId = unit.persistentID.Id;
        CommanderGameAccess.SetUnitHoldPosition(unit, false);
        ApplyPathOverride(unitId, unit, head);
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

    private static bool QueueForUnit(
        FactionHQ hq,
        Unit unit,
        CommanderOrderKind kind,
        GlobalPosition destination,
        float radius,
        bool append)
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
            // A replaced plan gives back whatever a MOVE FAST order had overridden.
            RestorePathOverride(unitId);
            queue.Orders.Clear();
        }
        else if (queue.Orders.Count >= CommanderState.MaxOrdersPerUnit)
        {
            return false;
        }

        queue.Orders.Add(new QueuedOrder
        {
            Kind = (byte)kind,
            Position = destination,
            Radius = radius,
        });

        // The head is handed to the game at once when the unit has nothing in flight; a later entry waits until the
        // earlier one arrives, so a unit never gets its destination rewritten under it.
        if (queue.Orders.Count == 1 || queue.Orders[0].AppliedAt <= 0f)
        {
            ApplyHead(queue, unit);
        }

        return true;
    }

    /// <summary>
    /// A MOVE FAST order travels by road (M11-B): the direct path is switched off for the unit until the order
    /// finishes, and the setting it had is remembered so it can be given back.
    /// </summary>
    private static void ApplyPathOverride(uint unitId, Unit unit, QueuedOrder order)
    {
        if (order.Kind != (byte)CommanderOrderKind.MoveFast || pathOverrides.ContainsKey(unitId))
        {
            return;
        }

        if (CommanderDirectPathService.TryGetDirectPath(unit, out bool hadDirectPath) && hadDirectPath)
        {
            if (CommanderDirectPathService.TrySetDirectPath(unit, false))
            {
                pathOverrides[unitId] = hadDirectPath;
            }
        }
    }

    /// <summary>Gives a unit its own road setting back after a MOVE FAST order (or when its plan is dropped).</summary>
    private static void RestorePathOverride(uint unitId)
    {
        if (!pathOverrides.TryGetValue(unitId, out bool hadDirectPath))
        {
            return;
        }

        pathOverrides.Remove(unitId);
        if (hadDirectPath && new PersistentID { Id = unitId }.TryGetUnit(out Unit unit) && unit != null)
        {
            CommanderDirectPathService.TrySetDirectPath(unit, true);
        }
    }

    internal static void ResetSession()
    {
        queues.Clear();
        pathOverrides.Clear();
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
                    Radius = order.Radius,
                });
            }
        }

        state.Revision++;
        CommanderStateService.NotifyChanged(hq);
    }
}
