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
/// <para>M11-F adds the two behaviours the head carries: an ATTACK holds its ground while the unit is engaging a
/// contact and resumes when the area is clear, and the transport mode (across country or by the road network) is
/// part of the order instead of a per-unit setting.</para>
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

    /// <summary>How far a followed target has to move before the unit's destination is re-issued (M11-C).</summary>
    private const float TargetFollowMeters = 25f;

    /// <summary>
    /// How far a followed target has to move before the synced marker is moved with it (M11-C revision, owner
    /// report): the ATTACK marker sits on the attacked unit and tracks it while it lives, so a client sees it move
    /// instead of staying on the point where the order was given.
    /// </summary>
    private const float TargetMarkerFollowMeters = 2f;

    /// <summary>
    /// How long an attack-move waits after the last contact before it resumes (M11-F). Longer than a reload, so a
    /// tank does not creep forward between two shots, and short enough that a cleared area moves on promptly.
    /// </summary>
    private const float EngagementGraceSeconds = 3f;

    private sealed class QueuedOrder
    {
        internal byte Kind;
        internal GlobalPosition Position;

        /// <summary>Area radius in metres for a FIRE POS order; 0 for a point order.</summary>
        internal float Radius;

        /// <summary>The hostile unit this entry names ("attack this unit", M11-C); 0 for a point order.</summary>
        internal uint TargetUnitId;

        /// <summary>
        /// The point the unit was last sent to for a target order. Separate from <see cref="Position"/> since the
        /// marker follows the target every few metres while the destination is only re-issued on a big move
        /// (M11-C revision).
        /// </summary>
        internal GlobalPosition TargetDestination;

        /// <summary>When this entry was handed to the unit; 0 while it has not been applied yet.</summary>
        internal float AppliedAt;

        /// <summary>True while an attack-move is stopped and holding because the unit is engaging something.</summary>
        internal bool Paused;

        /// <summary>When the unit was last seen engaging, so the grace window can be measured from it.</summary>
        internal float LastEngagedAt;
    }

    private sealed class UnitQueue
    {
        internal FactionHQ? Hq;
        internal List<QueuedOrder> Orders = new();
    }

    private static readonly Dictionary<uint, UnitQueue> queues = new();

    /// <summary>
    /// Units that reached the end of an ATTACK / FAST ATTACK order and are holding there (M11-T): the waypoint is
    /// consumed on arrival, so without this the unit would no longer count as "under an attack order" and a
    /// Commander-owned artillery piece would hold its fire the moment it arrived (M11-J gates its target search on
    /// an engage order). Cleared by the next order, STOP, or any foreign destination.
    /// </summary>
    private static readonly HashSet<uint> arrivedAttackers = new();
    private static readonly List<uint> staleScratch = new();
    private static readonly List<FactionHQ> changedHqScratch = new();
    private static readonly List<Unit> unitScratch = new();
    private static readonly List<CommanderMoveService.MoveTarget> targetScratch = new();

    /// <summary>Fixed radius of a FIRE POS area (M11-F: the wheel sizing is gone, the area is not player-sized).</summary>
    private const float DefaultFirePosRadiusMeters = 80f;
    private static float nextTickAt;

    /// <summary>
    /// The unit whose head order this service is applying right now. The destination patch reads it so an order
    /// this service issued does not look like a foreign order and clear its own queue.
    /// </summary>
    private static uint issuingForUnitId;

    /// <summary>Set when a followed target moved far enough to need a new snapshot (M11-C revision).</summary>
    private static bool markerMoved;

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
        uint targetUnitId,
        out string error)
    {
        if (hq == null || hq.faction == null)
        {
            error = "No faction.";
            return false;
        }

        // "Attack this unit" (M11-C, O6): the target has to be a live hostile unit. LOAD (M17, O51) names a
        // friendly trailer or container instead; UNLOAD needs a clicked ground point.
        GroundVehicle? loadTarget = null;
        if (kind == CommanderOrderKind.Load)
        {
            if (targetUnitId == 0u
                || !new PersistentID { Id = targetUnitId }.TryGetUnit(out Unit payloadUnit)
                || payloadUnit == null
                || payloadUnit.disabled
                || payloadUnit is not GroundVehicle payloadVehicle
                || !CommanderMobileEmplacementService.IsPayloadUnit(payloadVehicle)
                || !CommanderGameAccess.IsFriendlyUnit(payloadVehicle, hq))
            {
                error = "Right-click a friendly trailer or container.";
                return false;
            }

            loadTarget = payloadVehicle;
        }
        else if (kind == CommanderOrderKind.Unload && !hasGroundDestination)
        {
            error = "Right-click the unloading point on the ground.";
            return false;
        }
        else if (targetUnitId != 0u
            && (!new PersistentID { Id = targetUnitId }.TryGetUnit(out Unit targetUnit)
                || targetUnit == null
                || targetUnit.disabled
                || CommanderGameAccess.IsFriendlyUnit(targetUnit, hq)))
        {
            error = "That is not an enemy unit.";
            return false;
        }

        CommanderMobileEmplacementService? emplacementService = CommanderMobileEmplacementService.Instance;
        string lastRefusal = string.Empty;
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

            // A payload inside an active carry is not a commandable unit of its own (M17, O51).
            if (!CommanderMobileEmplacementService.IsHaulerUnit(unit)
                && emplacementService?.IsPayloadBusy(unit) == true)
            {
                continue;
            }

            if (!AcceptsKind(unit, kind, hasGroundDestination, hasWaterDestination))
            {
                continue;
            }

            if (kind == CommanderOrderKind.Load)
            {
                string loadError = string.Empty;
                if (emplacementService == null || !emplacementService.CanQueueLoad(hq, unit, loadTarget, out loadError))
                {
                    if (loadError.Length > 0)
                    {
                        lastRefusal = loadError;
                    }

                    continue;
                }
            }
            else if (kind == CommanderOrderKind.Unload)
            {
                string unloadError = string.Empty;
                bool allowPendingLoad = HasQueuedLoad(unitId);
                if (emplacementService == null || !emplacementService.CanQueueUnload(hq, unit, allowPendingLoad, out unloadError))
                {
                    if (unloadError.Length > 0)
                    {
                        lastRefusal = unloadError;
                    }

                    continue;
                }
            }

            // A builder on a build order takes the player's order instead (M11-L, O14): the assignment is released
            // and the site goes back to the waiting list for the closest free builder, nothing refunded (U17).
            CommanderBuildOrderService.ReleaseBuilderForUnit(unitId);

            // A unit driving to a depot to be disbanded takes any new order instead: the drive is cancelled and the
            // order proceeds (owner report after M11-G). The destination written below replaces the gate point, so
            // the disband service sees a retasked unit and drops its entry as well.
            CommanderDisbandService.CancelDisband(unitId);

            if (!unitScratch.Contains(unit))
            {
                unitScratch.Add(unit);
            }
        }

        if (unitScratch.Count == 0)
        {
            error = lastRefusal.Length > 0 ? lastRefusal : "No unit in the selection can take that order.";
            return false;
        }

        if (kind == CommanderOrderKind.Load || kind == CommanderOrderKind.Unload)
        {
            // LOAD/UNLOAD drive to exactly the payload / drop point, never a formation slot (M17, O51).
            targetScratch.Clear();
            for (int i = 0; i < unitScratch.Count; i++)
            {
                Unit unit = unitScratch[i];
                GlobalPosition destination = kind == CommanderOrderKind.Load && loadTarget != null
                    ? loadTarget.transform.GlobalPosition()
                    : groundDestination;
                targetScratch.Add(new CommanderMoveService.MoveTarget { Unit = unit, Destination = destination });
            }
        }
        else
        {
            CommanderMoveService.ResolveMoveDestinations(
                hq,
                unitScratch,
                groundDestination,
                hasGroundDestination,
                waterDestination,
                hasWaterDestination,
                targetScratch);
        }

        // Artillery ATTACK / FAST ATTACK goes to a stand-off point at the gun's range instead of the clicked point
        // (M16-B, O47), so an indirect-fire piece stops at range instead of driving into close-quarters combat.
        if ((kind == CommanderOrderKind.Attack || kind == CommanderOrderKind.FastAttack) && hasGroundDestination)
        {
            for (int i = 0; i < targetScratch.Count; i++)
            {
                CommanderMoveService.MoveTarget target = targetScratch[i];
                if (CommanderArtilleryService.TryGetStandOffDestination(target.Unit, groundDestination, out GlobalPosition standOff))
                {
                    target.Destination = standOff;
                    targetScratch[i] = target;
                }
            }
        }

        float orderRadius = kind == CommanderOrderKind.FirePos
            ? Mathf.Clamp(radius > 0f ? radius : DefaultFirePosRadiusMeters, 1f, CommanderState.MaxOrderAreaRadius)
            : 0f;

        int queued = 0;
        for (int i = 0; i < targetScratch.Count; i++)
        {
            CommanderMoveService.MoveTarget target = targetScratch[i];
            if (QueueForUnit(hq, target.Unit, kind, target.Destination, orderRadius, append, targetUnitId))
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
            CommanderOrderKind.MoveFast or CommanderOrderKind.FastAttack or CommanderOrderKind.Reverse => unit is GroundVehicle && hasGround,
            CommanderOrderKind.Load => unit is GroundVehicle,
            CommanderOrderKind.Unload => unit is GroundVehicle && hasGround,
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

            // STOP is a command like any other: it cancels a pending destruction, a disband drive (M11-G, D41) and
            // a build assignment (M11-L, O14).
            CommanderDisbandService.CancelDestroy(unitId);
            CommanderDisbandService.CancelDisband(unitId);
            CommanderBuildOrderService.ReleaseBuilderForUnit(unitId, holdForPlayer: true);
            CommanderRepairOrderService.Cancel(unitId);
            CommanderWreckService.Cancel(unitId);
            CommanderMobileEmplacementService.Instance?.CancelHandlingForOrder(unitId);
            arrivedAttackers.Remove(unitId);

            if (queues.Remove(unitId))
            {
                ClearTransportMode(unitId);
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

        // Re-applying the waypoint the unit is already driving to (the base game re-issuing the current
        // destination, a mod path change) is not a foreign order, so the rest of the plan survives.
        if (queue.Orders.Count > 0 && CommanderGameAccess.ApproximatelyEqual(queue.Orders[0].Position, destination, 5f))
        {
            return;
        }

        queues.Remove(unitId);
        ClearTransportMode(unitId);
        arrivedAttackers.Remove(unitId);
        CommanderMobileEmplacementService.Instance?.CancelHandlingForOrder(unitId);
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

        /// <summary>The hostile unit an "attack this unit" entry names (M11-C), 0 for a point order.</summary>
        internal uint TargetUnitId;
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
                    TargetUnitId = entry.TargetUnitId,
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

            markerMoved = false;
            bool advanced = Advance(queue, unit, out bool headConsumed);
            if (!advanced)
            {
                staleScratch.Add(pair.Key);
            }
            else if ((headConsumed || markerMoved) && queue.Hq != null && !changedHqScratch.Contains(queue.Hq))
            {
                // A finished waypoint - or a marker that followed its target - changes what the markers should
                // show, so the snapshot goes out again.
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
            ClearTransportMode(unitId);
        }

        for (int i = 0; i < changedHqScratch.Count; i++)
        {
            SyncState(changedHqScratch[i]);
        }
    }

    /// <summary>
    /// Advances one unit's queue by one entry at most: applies the head when it has not been handed over yet, pauses
    /// it while the unit is engaging, pops it on arrival or timeout and applies the next. Returns false when the
    /// unit has no orders left.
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

        // LOAD / UNLOAD (M17, O51): the towing service owns the 10 s handling and the attached payload; the queue
        // only drives the hauler to the pickup/staging point and consumes the order when the service is done.
        if (head.Kind == (byte)CommanderOrderKind.Load || head.Kind == (byte)CommanderOrderKind.Unload)
        {
            bool active = head.Kind == (byte)CommanderOrderKind.Load
                ? TickLoadOrder(unit, head)
                : TickUnloadOrder(unit, head);
            if (active)
            {
                return true;
            }

            ClearTransportMode(unit);
            queue.Orders.RemoveAt(0);
            headConsumed = true;
            if (queue.Orders.Count == 0)
            {
                return false;
            }

            ApplyHead(queue, unit);
            return true;
        }

        // "Attack this unit" (M11-C, O6): the order follows one named hostile unit, stops and engages it, and is
        // consumed when that unit is gone. It has no arrival test and no timeout while the target lives.
        if (head.TargetUnitId != 0u)
        {
            if (TickTargetOrder(unit, head))
            {
                return true;
            }

            ClearTransportMode(unit);
            queue.Orders.RemoveAt(0);
            headConsumed = true;
            if (queue.Orders.Count == 0)
            {
                return false;
            }

            ApplyHead(queue, unit);
            return true;
        }

        // An attack-move that meets a contact stops and fights instead of driving past it (M11-F, owner report).
        // While it is paused neither the arrival test nor the entry timeout runs: the waypoint simply waits.
        if (IsEngagementOrder(head.Kind) && TickEngagement(unit, head))
        {
            return true;
        }

        float tolerance = unit is Ship ? ShipArrivalToleranceMeters : GroundArrivalToleranceMeters;
        if (head.Kind == (byte)CommanderOrderKind.FirePos && head.Radius > 0f)
        {
            // A designated area is reached when the unit is inside the circle, not when it touches the centre.
            tolerance = Mathf.Max(tolerance, head.Radius);
        }

        // An artillery ATTACK arrives at its stand-off point, not at the clicked target (M16-B).
        GlobalPosition arrivalPoint = ResolveOrderDestination(unit, head.Kind, head.Position);
        float distance = CommanderGameAccess.HorizontalDistance(unit.transform.position, arrivalPoint.ToLocalPosition());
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
            if (IsEngagementOrder(head.Kind))
            {
                // The waypoint is done but the piece keeps fighting from where it stands: the hold-at-the-end of an
                // ATTACK still counts as an engage order (M11-T).
                arrivedAttackers.Add(unit.persistentID.Id);
            }
        }

        ClearTransportMode(unit);
        queue.Orders.RemoveAt(0);
        headConsumed = true;
        if (queue.Orders.Count == 0)
        {
            return false;
        }

        ApplyHead(queue, unit);
        return true;
    }

    /// <summary>True for the orders that stop and fight when they meet an enemy: ATTACK and FAST ATTACK (M11-F, M11-H).</summary>
    private static bool IsEngagementOrder(byte kind)
    {
        return kind == (byte)CommanderOrderKind.Attack || kind == (byte)CommanderOrderKind.FastAttack;
    }

    /// <summary>
    /// The stop-and-engage state machine of one attack-move (M11-F, owner report): while the unit reports a target
    /// or recent firing it holds position; once nothing has been reported for the grace window it resumes to its
    /// waypoint - and gets the grace time back so a long fight cannot time the order out. Returns true while the
    /// entry is paused, i.e. must not be advanced this tick.
    /// </summary>
    private static bool TickEngagement(Unit unit, QueuedOrder head)
    {
        if (CommanderGameAccess.IsEngaging(unit))
        {
            head.LastEngagedAt = Time.unscaledTime;
            if (!head.Paused)
            {
                head.Paused = true;
                CommanderGameAccess.SetUnitHoldPosition(unit, true);
                WithIssueGuard(unit, () => StopInPlace(unit));
            }

            return true;
        }

        if (!head.Paused)
        {
            return false;
        }

        if (Time.unscaledTime - head.LastEngagedAt < EngagementGraceSeconds)
        {
            // Inside the grace window: stay put a moment longer, so a reload does not restart the march.
            return true;
        }

        head.Paused = false;
        CommanderGameAccess.SetUnitHoldPosition(unit, false);
        head.AppliedAt = Time.unscaledTime;
        WithIssueGuard(unit, () =>
        {
            // Re-apply the waypoint under the current transport mode; the pause cost the unit no travel time.
            ApplyTransportMode(unit, head);
            CommanderGameAccess.TrySetDestination(unit, ResolveOrderDestination(unit, head.Kind, head.Position));
        });
        return false;
    }

    /// <summary>
    /// The "attack this unit" order (M11-C, O6): drive at the named hostile unit while it lives, hold where the unit
    /// is once it is engaging it, and report false when the target is gone so the entry is consumed. A moving target
    /// is followed by re-issuing the destination when it has drifted further than <see cref="TargetFollowMeters"/>.
    /// </summary>
    private static bool TickTargetOrder(Unit unit, QueuedOrder head)
    {
        if (!new PersistentID { Id = head.TargetUnitId }.TryGetUnit(out Unit target) || target == null || target.disabled)
        {
            return false;
        }

        GlobalPosition targetPosition = target.transform.GlobalPosition();

        // The marker follows the attacked unit for as long as it lives and is visible: its position in the synced
        // queue entry is the target's position, so host and client both draw the ATTACK marker on the enemy and it
        // tags along while the enemy moves (owner report, M11-C revision).
        FollowTargetMarker(head, targetPosition);

        if (CommanderGameAccess.IsEngaging(unit))
        {
            if (!head.Paused)
            {
                head.Paused = true;
                head.LastEngagedAt = Time.unscaledTime;
                CommanderGameAccess.SetUnitHoldPosition(unit, true);
                WithIssueGuard(unit, () => StopInPlace(unit));
            }

            return true;
        }

        if (head.Paused)
        {
            head.Paused = false;
            CommanderGameAccess.SetUnitHoldPosition(unit, false);
            ReissueTargetDestination(unit, head, targetPosition);
            return true;
        }

        if (!CommanderGameAccess.ApproximatelyEqual(head.TargetDestination, targetPosition, TargetFollowMeters))
        {
            ReissueTargetDestination(unit, head, targetPosition);
        }

        // No timeout while the target lives: the order ends when the target does, not when the clock runs out.
        head.AppliedAt = Time.unscaledTime;
        return true;
    }

    /// <summary>Sends the unit at the target's current position and remembers it as the last issued destination.</summary>
    private static void ReissueTargetDestination(Unit unit, QueuedOrder head, GlobalPosition targetPosition)
    {
        head.TargetDestination = targetPosition;
        GlobalPosition destination = ResolveOrderDestination(unit, head.Kind, targetPosition);
        WithIssueGuard(unit, () => CommanderGameAccess.TrySetDestination(unit, destination));
    }

    /// <summary>
    /// The point an order actually drives to: for an artillery ATTACK / FAST ATTACK it is the gun-range stand-off
    /// point from the clicked target (M16-B, O47), for every other order the requested point itself.
    /// </summary>
    private static GlobalPosition ResolveOrderDestination(Unit unit, byte kind, GlobalPosition requested)
    {
        if ((kind == (byte)CommanderOrderKind.Attack || kind == (byte)CommanderOrderKind.FastAttack)
            && CommanderArtilleryService.TryGetStandOffDestination(unit, requested, out GlobalPosition standOff))
        {
            return standOff;
        }

        return requested;
    }

    /// <summary>
    /// Moves the order's marker onto the followed unit (M11-C revision): the synced entry's position is what the
    /// world markers and the selection card draw, so it tracks the target while it is visible and alive. Small
    /// moves are ignored (<see cref="TargetMarkerFollowMeters"/>) so a jittering target does not sync every tick.
    /// </summary>
    private static void FollowTargetMarker(QueuedOrder head, GlobalPosition targetPosition)
    {
        if (CommanderGameAccess.ApproximatelyEqual(head.Position, targetPosition, TargetMarkerFollowMeters))
        {
            return;
        }

        head.Position = targetPosition;
        markerMoved = true;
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
                WithIssueGuard(unit, () => StopInPlace(unit));
                break;

            case CommanderOrderKind.Reverse:
                // The retreat is over: hand the unit back to ordinary control (the reverse drive itself was ended
                // by ClearTransportMode on the way here).
                CommanderGameAccess.SetUnitHoldPosition(unit, false);
                break;
        }
    }

    /// <summary>Stops the unit where it is by re-applying its own position as the destination.</summary>
    private static void StopInPlace(Unit unit)
    {
        CommanderGameAccess.GetUnitCommand(unit)?.SetDestination(unit.transform.GlobalPosition(), false);
    }

    /// <summary>
    /// Runs a destination write this service owns. The destination patch reads <see cref="issuingForUnitId"/> so a
    /// write of ours is not mistaken for somebody else taking the unit and does not clear the queue.
    /// </summary>
    private static void WithIssueGuard(Unit unit, System.Action action)
    {
        issuingForUnitId = unit.persistentID.Id;
        try
        {
            action();
        }
        finally
        {
            issuingForUnitId = 0u;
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
            (byte)CommanderOrderKind.FastAttack => "FAST ATTACK",
            (byte)CommanderOrderKind.Reverse => "REVERSE",
            (byte)CommanderOrderKind.Load => "LOAD",
            (byte)CommanderOrderKind.Unload => "UNLOAD",
            _ => "MOVE",
        };
    }

    private static void ApplyHead(UnitQueue queue, Unit unit)
    {
        QueuedOrder head = queue.Orders[0];
        uint unitId = unit.persistentID.Id;
        CommanderGameAccess.SetUnitHoldPosition(unit, false);
        head.Paused = false;
        head.LastEngagedAt = 0f;

        // A new head replaces any reverse drive the previous one had (M11-L revision).
        bool reverse = head.Kind == (byte)CommanderOrderKind.Reverse;
        if (!reverse)
        {
            CommanderReverseService.Stop(unitId);
        }

        // The mode is set before the destination so the very first pathfinder run already uses it; the destination
        // write runs under the guard so the destination patch does not read it as somebody else taking the unit.
        issuingForUnitId = unitId;
        bool applied;
        try
        {
            ApplyTransportMode(unit, head);
            if (head.Kind == (byte)CommanderOrderKind.Load)
            {
                applied = ApplyLoadHead(queue.Hq, unit, head);
            }
            else if (head.Kind == (byte)CommanderOrderKind.Unload)
            {
                applied = ApplyUnloadHead(unit, head);
            }
            else if (reverse)
            {
                // REVERSE (O8): the base game cannot back a vehicle up, so the mod does it (CommanderReverseService).
                // The unit is stopped where it is and holds, so its own steering never drives it forwards meanwhile.
                CommanderGameAccess.SetUnitHoldPosition(unit, true);
                StopInPlace(unit);
                CommanderReverseService.Begin(unit, head.Position);
                applied = true;
            }
            else
            {
                applied = CommanderGameAccess.TrySetDestination(unit, ResolveOrderDestination(unit, head.Kind, head.Position));
            }
        }
        finally
        {
            issuingForUnitId = 0u;
        }

        // A failed apply (no unit command yet) is retried on the next tick instead of being counted as issued.
        head.AppliedAt = applied ? Time.unscaledTime : 0f;
        if (head.Kind != (byte)CommanderOrderKind.Load && head.Kind != (byte)CommanderOrderKind.Unload)
        {
            head.TargetDestination = head.Position;
        }
    }

    /// <summary>True when this unit already has a queued LOAD ahead of a new UNLOAD (M17, O51: LOAD then UNLOAD).</summary>
    private static bool HasQueuedLoad(uint unitId)
    {
        if (unitId == 0u || !queues.TryGetValue(unitId, out UnitQueue queue))
        {
            return false;
        }

        for (int i = 0; i < queue.Orders.Count; i++)
        {
            if (queue.Orders[i].Kind == (byte)CommanderOrderKind.Load)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Hands a LOAD head to the towing service: approach on the road network, or start the 10 s load.</summary>
    private static bool ApplyLoadHead(FactionHQ? hq, Unit unit, QueuedOrder head)
    {
        CommanderMobileEmplacementService? service = CommanderMobileEmplacementService.Instance;
        if (service == null || unit is not GroundVehicle hauler)
        {
            return true;
        }

        if (!new PersistentID { Id = head.TargetUnitId }.TryGetUnit(out Unit payloadUnit)
            || payloadUnit is not GroundVehicle payload
            || payload.disabled
            || !service.BeginLoadOrder(hq, hauler, payload))
        {
            // Invalid target or pair: let the next tick consume the entry instead of retrying forever.
            return true;
        }

        head.Position = payload.transform.GlobalPosition();
        if (CommanderGameAccess.HorizontalDistance(hauler.transform.position, payload.transform.position) <= CommanderMobileEmplacementService.LoadReachMeters
            && Mathf.Abs(hauler.speed) <= 3f)
        {
            service.TryStartLoading(hauler, out _);
            return true;
        }

        GlobalPosition approach = CommanderMobileEmplacementService.GetLoadApproachPoint(hauler, payload);
        return CommanderGameAccess.TrySetDestination(unit, approach);
    }

    /// <summary>Hands an UNLOAD head to the towing service: drive clear of the drop point, then start the 10 s unload.</summary>
    private static bool ApplyUnloadHead(Unit unit, QueuedOrder head)
    {
        CommanderMobileEmplacementService? service = CommanderMobileEmplacementService.Instance;
        if (service == null || unit is not GroundVehicle hauler)
        {
            return true;
        }

        if (!service.TryGetCarriedPayload(hauler, out GroundVehicle payload))
        {
            return true;
        }

        GlobalPosition staging = CommanderMobileEmplacementService.GetUnloadStagingPoint(hauler, payload, head.Position);
        head.TargetDestination = staging;
        if (HasArrivedAt(hauler, staging, 5f))
        {
            service.TryStartUnloading(hauler, head.Position);
            return true;
        }

        return CommanderGameAccess.TrySetDestination(unit, staging);
    }

    /// <summary>
    /// One tick of a LOAD head (M17, O51): keeps the marker on the payload, starts the 10 s load when the hauler is
    /// in reach and drops the entry when the payload is lost or the approach times out.
    /// </summary>
    private static bool TickLoadOrder(Unit unit, QueuedOrder head)
    {
        CommanderMobileEmplacementService? service = CommanderMobileEmplacementService.Instance;
        if (service == null || unit is not GroundVehicle hauler)
        {
            return false;
        }

        if (!service.TryGetStage(hauler, out CommanderCarryStage stage))
        {
            return false;
        }

        if (stage == CommanderCarryStage.Carried || stage == CommanderCarryStage.Unloading)
        {
            return false;
        }

        if (stage == CommanderCarryStage.Loading)
        {
            if (Time.unscaledTime - head.AppliedAt > OrderTimeoutSeconds)
            {
                service.CancelHandlingForOrder(hauler.persistentID.Id);
                return false;
            }

            return true;
        }

        if (!new PersistentID { Id = head.TargetUnitId }.TryGetUnit(out Unit payloadUnit)
            || payloadUnit is not GroundVehicle payload
            || payload.disabled)
        {
            service.CancelHandlingForOrder(hauler.persistentID.Id);
            return false;
        }

        GlobalPosition payloadPosition = payload.transform.GlobalPosition();
        if (!CommanderGameAccess.ApproximatelyEqual(head.Position, payloadPosition, TargetMarkerFollowMeters))
        {
            head.Position = payloadPosition;
            markerMoved = true;
        }

        if (CommanderGameAccess.HorizontalDistance(hauler.transform.position, payload.transform.position)
                <= CommanderMobileEmplacementService.LoadReachMeters
            && Mathf.Abs(hauler.speed) <= 3f)
        {
            if (service.TryStartLoading(hauler, out _))
            {
                head.AppliedAt = Time.unscaledTime;
                return true;
            }

            return false;
        }

        if (Time.unscaledTime - head.AppliedAt > OrderTimeoutSeconds)
        {
            CommanderPlugin.Log.LogInfo(
                $"Commander order queue: {CommanderGameAccess.GetUnitLabel(unit)} did not reach the payload to load in {OrderTimeoutSeconds:0} s; skipping it.");
            service.CancelHandlingForOrder(hauler.persistentID.Id);
            return false;
        }

        return true;
    }

    /// <summary>
    /// One tick of an UNLOAD head (M17, O51): starts the 10 s unload once the hauler has parked clear of the drop
    /// point and consumes the entry once the towing service has set the payload down, or after the timeout.
    /// </summary>
    private static bool TickUnloadOrder(Unit unit, QueuedOrder head)
    {
        CommanderMobileEmplacementService? service = CommanderMobileEmplacementService.Instance;
        if (service == null || unit is not GroundVehicle hauler || !service.TryGetStage(hauler, out CommanderCarryStage stage))
        {
            return false;
        }

        if (stage == CommanderCarryStage.Unloading)
        {
            return service.IsCarrying(hauler);
        }

        if (stage != CommanderCarryStage.Carried)
        {
            return false;
        }

        if (!service.TryGetCarriedPayload(hauler, out GroundVehicle payload))
        {
            return false;
        }

        GlobalPosition staging = head.TargetDestination;
        if (HasArrivedAt(hauler, staging, 5f))
        {
            if (service.TryStartUnloading(hauler, head.Position))
            {
                head.AppliedAt = Time.unscaledTime;
                return true;
            }

            return false;
        }

        if (Time.unscaledTime - head.AppliedAt > OrderTimeoutSeconds)
        {
            CommanderPlugin.Log.LogInfo(
                $"Commander order queue: {CommanderGameAccess.GetUnitLabel(unit)} could not reach the unload point in {OrderTimeoutSeconds:0} s; setting the payload down here.");
            service.SetDownPayloadSafely(hauler);
            return false;
        }

        return true;
    }

    private static bool HasArrivedAt(GroundVehicle vehicle, GlobalPosition destination, float tolerance)
    {
        return CommanderGameAccess.HorizontalDistance(vehicle.transform.position, destination.ToLocalPosition()) <= tolerance
            && Mathf.Abs(vehicle.speed) <= 2f;
    }

    private static bool QueueForUnit(
        FactionHQ hq,
        Unit unit,
        CommanderOrderKind kind,
        GlobalPosition destination,
        float radius,
        bool append,
        uint targetUnitId)
    {
        uint unitId = unit.persistentID.Id;
        if (unitId == 0u)
        {
            return false;
        }

        // Any order given to a unit cancels the destroy grace period it may be under (M11-G, D41) and a repair order
        // it was given by hand (M11-V).
        CommanderDisbandService.CancelDestroy(unitId);
        CommanderRepairOrderService.Cancel(unitId);
        CommanderWreckService.Cancel(unitId);

        if (!queues.TryGetValue(unitId, out UnitQueue? queue))
        {
            queue = new UnitQueue { Hq = hq };
            queues[unitId] = queue;
        }

        queue.Hq = hq;
        arrivedAttackers.Remove(unitId);
        if (!append)
        {
            // A replaced plan drops the previous head's transport mode and any load/unload handling in progress;
            // an attached payload stays attached (M17, O51). The new head sets its own mode below.
            ClearTransportMode(unit);
            CommanderMobileEmplacementService.Instance?.CancelHandlingForOrder(unitId);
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
            TargetUnitId = targetUnitId,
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
    /// The transport mode is part of the order (O1, D41): MOVE FAST and FAST ATTACK travel by the base game's road
    /// network, every other ground order drives across country. There is no persistent per-unit setting any more -
    /// the mode is set when the head is handed to the unit and cleared when the entry ends.
    /// </summary>
    private static void ApplyTransportMode(Unit unit, QueuedOrder order)
    {
        bool useRoads = order.Kind == (byte)CommanderOrderKind.MoveFast
            || order.Kind == (byte)CommanderOrderKind.FastAttack
            || order.Kind == (byte)CommanderOrderKind.Load;
        CommanderDirectPathService.TrySetCrossCountry(unit, !useRoads);
    }

    /// <summary>
    /// Back to the base game's own travel (the road network) once the ordered travel is over. Nothing has to be
    /// re-applied: the mode only matters for the next pathfinder run, and at this point the unit either arrived or
    /// its plan is gone.
    /// </summary>
    private static void ClearTransportMode(Unit unit)
    {
        CommanderDirectPathService.TrySetCrossCountry(unit, false);

        // Any ending of the ordered travel also ends a reverse drive (M11-L revision).
        CommanderReverseService.Stop(unit.persistentID.Id);
    }

    /// <summary>The same, from a unit id where only the id is known (queue drop, foreign order, dead unit).</summary>
    private static void ClearTransportMode(uint unitId)
    {
        if (new PersistentID { Id = unitId }.TryGetUnit(out Unit unit) && unit != null && !unit.disabled)
        {
            ClearTransportMode(unit);
        }
    }

    /// <summary>
    /// True when this unit is executing a Commander order. The builder pick reads it so an automatic assignment
    /// never takes a unit off a player order (M11-L, O14).
    /// </summary>
    internal static bool HasOrders(uint unitId)
    {
        return unitId != 0u && queues.TryGetValue(unitId, out UnitQueue? queue) && queue.Orders.Count > 0;
    }

    /// <summary>
    /// True when the unit's head order is one the base game's own target search may execute: ATTACK, FAST ATTACK or
    /// an attack on a named unit. The artillery ownership rule reads it so a Commander-owned piece only acquires a
    /// target while the player has ordered it to fight (M11-J); FIRE POS is deliberately not one of them, because it
    /// assigns its own area target (M11-K).
    /// </summary>
    internal static bool HasEngageOrder(uint unitId)
    {
        if (unitId == 0u)
        {
            return false;
        }

        if (queues.TryGetValue(unitId, out UnitQueue? queue) && queue.Orders.Count > 0)
        {
            QueuedOrder head = queue.Orders[0];
            return head.TargetUnitId != 0u
                || head.Kind == (byte)CommanderOrderKind.Attack
                || head.Kind == (byte)CommanderOrderKind.FastAttack;
        }

        // The hold at the end of an arrived ATTACK / FAST ATTACK keeps the unit engaged (M11-T): the piece stays
        // free to acquire and fire at whatever comes into its arc. The flag dies with the unit or the hold.
        if (!arrivedAttackers.Contains(unitId))
        {
            return false;
        }

        if (!new PersistentID { Id = unitId }.TryGetUnit(out Unit unit) || unit == null || unit.disabled)
        {
            arrivedAttackers.Remove(unitId);
            return false;
        }

        return true;
    }

    /// <summary>
    /// The order a unit is executing right now, read from the server's own queue rather than the synced copy the HUD
    /// reads: services that react to the head order every tick (the artillery fire control, M11-K) need the live
    /// entry with its area radius.
    /// </summary>
    internal static bool TryGetHeadOrder(uint unitId, out QueuedWaypoint head)
    {
        if (unitId != 0u && queues.TryGetValue(unitId, out UnitQueue? queue) && queue.Orders.Count > 0)
        {
            QueuedOrder order = queue.Orders[0];
            head = new QueuedWaypoint
            {
                Position = order.Position,
                Kind = order.Kind,
                Radius = order.Radius,
                TargetUnitId = order.TargetUnitId,
            };
            return true;
        }

        head = default;
        return false;
    }

    /// <summary>Drops a unit's queue outright, without a snapshot: the unit is gone (destroyed, M11-G).</summary>
    internal static void Forget(uint unitId)
    {
        arrivedAttackers.Remove(unitId);
        if (queues.Remove(unitId))
        {
            ClearTransportMode(unitId);
        }
    }

    internal static void ResetSession()
    {
        queues.Clear();
        arrivedAttackers.Clear();
        staleScratch.Clear();
        changedHqScratch.Clear();
        unitScratch.Clear();
        targetScratch.Clear();
        issuingForUnitId = 0u;
        markerMoved = false;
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
                    TargetUnitId = order.TargetUnitId,
                });
            }
        }

        state.Revision++;
        CommanderStateService.NotifyChanged(hq);
    }
}
