using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The builder leg of a construction order (D11, D15, M9): an order is placed, paid for and recorded here; the
/// closest CEV or jackknife is tasked to drive to the site, then parks at the outline and constructs the building
/// over a build time proportional to its cost. A factory is put to work on its product when the build finishes; a
/// emplacement is just registered as a Commander building.
/// The builder only has to touch the outside of the planned ground footprint - the centre of a large factory is
/// inside the area where the building will spawn, which left builders stuck trying to drive into it (owner bug).
/// If the builder dies or is lost on the way, another builder is tasked; with none left the order is dropped and the
/// money refunded. The builder's move order is re-issued if it drifts, so a stray order does not silently strand the
/// build. Pending orders are mirrored into <see cref="CommanderState.PendingBuilds"/> so a client can draw and
/// select the amber footprint (UI-3) and send cancel/assign intents. Server only for mutations.
/// </summary>
internal static class CommanderBuildOrderService
{
    private const float TickIntervalSeconds = 0.5f;

    /// <summary>
    /// How close the builder's centre has to get to the footprint outline to start building. Wider than the standoff
    /// because the base game's steering drops the waypoint 5 m short of it (<c>PathfindingAgent.GetSteerpoint</c>)
    /// and the vehicle then brakes over a few more metres, so the builder can come to rest short of the approach
    /// point; 15 m still leaves it clearly outside the footprint (M11-N, O20).
    /// </summary>
    private const float OutlineTouchToleranceMeters = 15f;

    /// <summary>How far outside the outline the builder is sent to; the arrangement is a touch, not a collision.</summary>
    private const float FootprintStandoffMeters = 6f;

    /// <summary>
    /// How far outside the outline a builder that overshot into the footprint is sent (M11-N, O20): the steering drops
    /// the waypoint 5 m short, so a 10 m standoff still ends at least 5 m outside the outline - the build then starts
    /// as soon as the builder has driven out instead of it stopping just inside.
    /// </summary>
    private const float ExitStandoffMeters = 10f;

    /// <summary>How often the move order is re-issued so a drifted builder comes back.</summary>
    private const float ReissueIntervalSeconds = 4f;

    /// <summary>
    /// How far behind the hull a lone waypoint may sit before the base game's steering accepts it
    /// (<c>PathfindingAgent.GetSteerpoint</c> drops a waypoint that is behind the vehicle inside 60 m). The build
    /// order turns the hull toward its destination inside this window (M11-N, O20).
    /// </summary>
    private const float WaypointDropWindowMeters = 60f;

    /// <summary>
    /// How long a builder that the player stopped (STOP) is left alone before the automatic pick may send it to a
    /// site again (M11-L): without this, STOP would release the assignment and the next tick would hand the unit
    /// straight back, which would make the command useless on a builder.
    /// </summary>
    private const float PlayerHoldSeconds = 20f;

    private sealed class Pending
    {
        internal uint OrderId;
        internal FactionHQ? Hq;
        internal string BuildingKey = string.Empty;
        internal string ProductKey = string.Empty;
        internal GlobalPosition Position;
        internal float Yaw;
        internal float Cost;
        internal uint BuilderId;
        internal float NextReissueAt;
        internal float StartedAt;
        internal float BuildDuration;
        internal float BuildElapsed;
        internal bool Constructing;

        /// <summary>Set once the player has been told this order is waiting for a builder in range.</summary>
        internal bool WaitingNotified;

        /// <summary>When the current builder was assigned, so a builder that never arrives can be released (M11-L).</summary>
        internal float BuilderAssignedAt;

        /// <summary>
        /// The exit point chosen while the builder is inside the footprint (M11-N, O20). Kept while the builder is
        /// still inside: recomputing it from the builder's own position every tick made the chosen edge flip between
        /// the two nearest ones and spun the builder on the spot instead of driving it out.
        /// </summary>
        internal bool HasExitTarget;
        internal Vector3 ExitTarget;
        internal uint ExitBuilderId;
    }

    /// <summary>One measured order/builder gap, so the waiting orders can be matched closest-first (M9).</summary>
    private struct BuilderPair
    {
        internal Pending Order;
        internal Unit Builder;
        internal float Distance;
    }

    private static readonly List<Pending> pending = new();
    private static readonly List<Pending> waitingScratch = new();
    private static readonly List<Unit> freeBuilderScratch = new();
    private static readonly List<BuilderPair> buildPairsScratch = new();
    private static readonly List<FactionHQ> handledHqsScratch = new();
    private static readonly Dictionary<uint, float> playerHoldUntil = new();
    private static float nextTickAt;
    private static uint nextOrderId = 1u;
    private static float statusUntil;
    private static string statusText = string.Empty;

    internal static string StatusText => Time.unscaledTime <= statusUntil ? statusText : string.Empty;

    /// <summary>True when the builder is already tasked to a pending build order (server list or synced state).</summary>
    internal static bool IsBuilderAssigned(Unit? builder, uint exceptOrderId = 0u)
    {
        if (builder == null || builder.disabled)
        {
            return false;
        }

        uint builderId = builder.persistentID.Id;
        if (builderId == 0u)
        {
            return false;
        }

        for (int i = 0; i < pending.Count; i++)
        {
            Pending order = pending[i];
            if (order.OrderId != exceptOrderId && order.BuilderId == builderId)
            {
                return true;
            }
        }

        CommanderState? state = CommanderStateService.LocalState;
        if (state != null)
        {
            for (int i = 0; i < state.PendingBuilds.Count; i++)
            {
                CommanderPendingBuildEntry entry = state.PendingBuilds[i];
                if (entry.OrderId != exceptOrderId && entry.BuilderId == builderId)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// True when the builder may be picked up for a build order: he is not tasked to another pending order, has no
    /// repair job in hand and is not executing an order the player gave him (M11-L: a builder these auto-picks take
    /// off a player order would fight the player - O14). A builder finishing his build or idling after a drive is
    /// available again.
    /// </summary>
    internal static bool IsBuilderAvailable(Unit? builder, uint exceptOrderId = 0u)
    {
        return builder != null
            && !builder.disabled
            && CommanderConstructionService.IsBuilder(builder)
            && !IsBuilderAssigned(builder, exceptOrderId)
            && !CommanderRepairPatches.IsRepairingOrder(builder)
            && !CommanderRepairOrderService.HasOrder(builder.persistentID.Id)
            && !CommanderWreckService.HasOrder(builder.persistentID.Id)
            && !CommanderOrderQueueService.HasOrders(builder.persistentID.Id)
            && !IsPlayerHeld(builder.persistentID.Id);
    }

    /// <summary>True while a builder the player stopped is left out of the automatic pick (M11-L).</summary>
    private static bool IsPlayerHeld(uint builderId)
    {
        if (!playerHoldUntil.TryGetValue(builderId, out float until))
        {
            return false;
        }

        if (Time.unscaledTime < until)
        {
            return true;
        }

        playerHoldUntil.Remove(builderId);
        return false;
    }

    /// <summary>Number of pending build orders visible to the local player (from the synced state).</summary>
    internal static int PendingCount => CommanderStateService.LocalState?.PendingBuilds.Count ?? 0;

    /// <summary>One entry of the pending-build readout for the HUD (site, key, yaw, builder id).</summary>
    internal struct PendingView
    {
        internal uint OrderId;
        internal GlobalPosition Position;
        internal float Yaw;
        internal string BuildingKey;
        internal string ProductKey;
        internal float Cost;
        internal uint BuilderId;
        internal float Progress;
        internal bool IsSelected;
    }

    /// <summary>Fills <paramref name="into"/> with the pending orders from the synced state; for world markers and selection.</summary>
    internal static void CopyPending(List<PendingView> into)
    {
        into.Clear();
        CommanderState? state = CommanderStateService.LocalState;
        if (state == null)
        {
            return;
        }

        uint selectedOrderId = CommanderSelectionService.Instance?.SelectedPendingOrderId ?? 0u;
        for (int i = 0; i < state.PendingBuilds.Count; i++)
        {
            CommanderPendingBuildEntry entry = state.PendingBuilds[i];
            into.Add(new PendingView
            {
                OrderId = entry.OrderId,
                Position = new GlobalPosition(entry.X, entry.Y, entry.Z),
                Yaw = entry.Yaw,
                BuildingKey = entry.BuildingKey,
                ProductKey = entry.ProductKey,
                Cost = entry.Cost,
                BuilderId = entry.BuilderId,
                Progress = entry.Progress,
                IsSelected = selectedOrderId != 0u && selectedOrderId == entry.OrderId,
            });
        }
    }

    /// <summary>Finds the pending order whose ground footprint contains the world point (client hit-test).</summary>
    internal static bool TryGetPendingOrderAtScreenPoint(Vector2 screenPosition, out CommanderPendingBuildEntry entry)
    {
        entry = default;
        if (!CommanderGameAccess.TryRaycastWorldPosition(screenPosition, out GlobalPosition hit))
        {
            return false;
        }

        return TryGetPendingOrderAtWorldPoint(hit.ToLocalPosition(), out entry);
    }

    internal static bool TryGetPendingOrderAtWorldPoint(Vector3 localPoint, out CommanderPendingBuildEntry entry)
    {
        entry = default;
        CommanderState? state = CommanderStateService.LocalState;
        if (state == null)
        {
            return false;
        }

        float bestDistance = float.MaxValue;
        bool found = false;
        for (int i = 0; i < state.PendingBuilds.Count; i++)
        {
            CommanderPendingBuildEntry candidate = state.PendingBuilds[i];
            Vector3 centre = new(candidate.X, candidate.Y, candidate.Z);
            if (!CommanderConstructionService.ContainsFootprintPoint(centre, candidate.Yaw, candidate.BuildingKey, localPoint, 4f))
            {
                continue;
            }

            float distance = CommanderGameAccess.HorizontalDistance(centre, localPoint);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                entry = candidate;
                found = true;
            }
        }

        return found;
    }

    /// <summary>Server: record a paid build order and task a builder for it.</summary>
    internal static bool TryAdd(
        FactionHQ hq,
        string buildingKey,
        string productKey,
        GlobalPosition position,
        float yaw,
        float cost,
        Unit? builder,
        out string error)
    {
        if (hq == null)
        {
            error = "No faction.";
            return false;
        }

        if (pending.Count >= CommanderState.MaxPendingBuilds)
        {
            error = "Too many build orders are already pending.";
            return false;
        }

        if (builder != null && !IsBuilderAvailable(builder))
        {
            error = "That builder is already busy.";
            return false;
        }

        var order = new Pending
        {
            OrderId = nextOrderId++,
            Hq = hq,
            BuildingKey = buildingKey,
            ProductKey = productKey,
            Position = position,
            Yaw = yaw,
            Cost = cost,
            BuilderId = builder != null ? builder.persistentID.Id : 0u,
            BuilderAssignedAt = builder != null ? Time.unscaledTime : 0f,
            NextReissueAt = Time.unscaledTime + ReissueIntervalSeconds,
            StartedAt = Time.unscaledTime,
            BuildDuration = CommanderConstructionService.GetBuildSeconds(cost),
        };
        pending.Add(order);
        if (builder != null)
        {
            IssueMove(builder, order);
        }

        SyncState(hq);

        string label = CommanderFactoryCatalog.GetBuildingLabel(buildingKey);
        SetStatus(builder != null
            ? $"{CommanderGameAccess.GetUnitLabel(builder)} is driving to build the {label}."
            : $"{label} queued until a builder is free.");
        error = string.Empty;
        return true;
    }

    /// <summary>Server: cancel a pending order and refund the full cost (planned-build selection, UI-3).</summary>
    internal static bool TryCancel(FactionHQ hq, uint orderId, out string error)
    {
        for (int i = 0; i < pending.Count; i++)
        {
            Pending order = pending[i];
            if (order.OrderId != orderId || !ReferenceEquals(order.Hq, hq))
            {
                continue;
            }

            pending.RemoveAt(i);
            Unit? builder = ResolveBuilder(order);
            if (builder != null)
            {
                StopBuilder(builder, order.Hq);
            }

            string label = CommanderFactoryCatalog.GetBuildingLabel(order.BuildingKey);
            if (CommanderStateService.TryGetState(hq, out CommanderState state))
            {
                CommanderEconomyService.Credit(hq, state, order.Cost, $"refund: {label}");
            }

            SyncState(hq);
            SetStatus($"{label} order cancelled and refunded.");
            error = string.Empty;
            return true;
        }

        error = "That build order is no longer pending.";
        return false;
    }

    /// <summary>
    /// Server: send a chosen builder to a pending order, or the closest one when <paramref name="builderId"/> is 0.
    /// Right-clicking a planned footprint with a builder selected calls this with the selected builder.
    /// </summary>
    internal static bool TryAssignBuilder(FactionHQ hq, uint orderId, uint builderId, out string error)
    {
        for (int i = 0; i < pending.Count; i++)
        {
            Pending order = pending[i];
            if (order.OrderId != orderId || !ReferenceEquals(order.Hq, hq))
            {
                continue;
            }

            Unit? builder;
            if (builderId != 0u)
            {
                if (!new PersistentID { Id = builderId }.TryGetUnit(out builder)
                    || builder == null
                    || builder.disabled
                    || !CommanderConstructionService.IsBuilder(builder)
                    || !CommanderGameAccess.IsFriendlyUnit(builder, hq))
                {
                    error = "That unit cannot build.";
                    return false;
                }
            }
            else if (!CommanderConstructionService.TryFindNearestBuilder(hq, order.Position.ToLocalPosition(), out builder, out _))
            {
                error = $"No free CEV or jackknife within {CommanderSettings.BuilderAssignRangeMeters:0} m to build.";
                return false;
            }

            // A manual assignment may take a builder off another order; that order loses its builder and the next
            // tick picks a free one (or refunds when none is left) instead of two orders fighting over one unit.
            if (builderId != 0u)
            {
                for (int j = 0; j < pending.Count; j++)
                {
                    Pending other = pending[j];
                    if (!ReferenceEquals(other, order) && ReferenceEquals(other.Hq, hq) && other.BuilderId == builder.persistentID.Id)
                    {
                        other.BuilderId = 0u;
                        other.BuilderAssignedAt = 0f;
                        other.Constructing = false;
                    }
                }
            }

            order.BuilderId = builder.persistentID.Id;
            order.BuilderAssignedAt = Time.unscaledTime;
            order.WaitingNotified = false;
            order.NextReissueAt = Time.unscaledTime + ReissueIntervalSeconds;
            order.HasExitTarget = false;
            order.ExitBuilderId = 0u;
            IssueMove(builder, order);
            SyncState(hq);
            SetStatus($"{CommanderGameAccess.GetUnitLabel(builder)} takes over the build.");
            error = string.Empty;
            return true;
        }

        error = "That build order is no longer pending.";
        return false;
    }

    /// <summary>
    /// Server: hand a pending order back to the waiting list - no builder, no construction in progress, the money
    /// stays spent (U17). Called when the player gives that builder another order (M11-L, O14: the owner's builder
    /// stuck on terrain could not be pulled off a build) or when it times out on the way.
    /// </summary>
    private static bool ReleaseBuilder(Pending order)
    {
        if (order.BuilderId == 0u)
        {
            return false;
        }

        order.BuilderId = 0u;
        order.BuilderAssignedAt = 0f;
        order.Constructing = false;
        order.WaitingNotified = false;
        order.NextReissueAt = 0f;
        order.HasExitTarget = false;
        order.ExitBuilderId = 0u;
        return true;
    }

    /// <summary>
    /// Server: release whatever build order this unit is assigned to, so a player order can take it over. The site
    /// re-enters the waiting list and the next tick's assignment pass picks the closest free builder - which may be
    /// this one again once the player's order is done, and that is fine. Returns true when an order was released.
    /// </summary>
    internal static bool ReleaseBuilderForUnit(uint unitId, bool holdForPlayer = false)
    {
        if (unitId == 0u)
        {
            return false;
        }

        bool released = false;
        for (int i = 0; i < pending.Count; i++)
        {
            Pending order = pending[i];
            if (order.BuilderId != unitId || !ReleaseBuilder(order))
            {
                continue;
            }

            released = true;
            SyncState(order.Hq);
            string label = CommanderFactoryCatalog.GetBuildingLabel(order.BuildingKey);
            SetStatus($"{label} is waiting for a free builder.");
        }

        if (holdForPlayer)
        {
            // STOP: keep the automatic pick off this unit for a while, or the next tick would hand it straight back.
            playerHoldUntil[unitId] = Time.unscaledTime + PlayerHoldSeconds;
        }

        if (released && new PersistentID { Id = unitId }.TryGetUnit(out Unit unit) && unit != null && !unit.disabled)
        {
            // The released builder was holding at a site; it is the player's unit again - back to the base game's
            // own travel mode as well (M11-N).
            CommanderGameAccess.SetUnitHoldPosition(unit, false);
            ClearBuildTravelMode(unit, unit.NetworkHQ);
        }

        return released;
    }

    /// <summary>
    /// Server tick: watch builders, construct over the build time once they touch the outline from the outside,
    /// reassign or refund when the builder dies. A builder that leaves the site pauses the progress and is sent
    /// back; the work already done is kept.
    /// </summary>
    internal static void Tick()
    {
        if (pending.Count == 0 || Time.unscaledTime < nextTickAt)
        {
            return;
        }

        nextTickAt = Time.unscaledTime + TickIntervalSeconds;

        for (int i = pending.Count - 1; i >= 0; i--)
        {
            Pending order = pending[i];
            if (order.Hq == null || order.Hq.faction == null)
            {
                pending.RemoveAt(i);
                continue;
            }

            Unit? builder = ResolveBuilder(order);
            if (builder == null)
            {
                // No builder yet (or the previous one died): the paid order stays queued and the assignment pass
                // below picks a free builder, closest site first.
                if (order.BuilderId != 0u)
                {
                    order.BuilderId = 0u;
                    order.BuilderAssignedAt = 0f;
                    order.Constructing = false;
                    order.HasExitTarget = false;
                    order.ExitBuilderId = 0u;
                    SyncState(order.Hq);
                }

                continue;
            }

            float distance = CommanderConstructionService.HorizontalDistanceToFootprint(
                order.Position.ToLocalPosition(),
                order.Yaw,
                order.BuildingKey,
                builder.transform.position,
                out bool inside);
            if (!inside)
            {
                order.HasExitTarget = false;
            }

            bool atSite = !inside && distance <= OutlineTouchToleranceMeters;
            if (atSite)
            {
                if (!order.Constructing)
                {
                    order.Constructing = true;
                    StopBuilder(builder, order.Hq);
                    order.NextReissueAt = Time.unscaledTime + ReissueIntervalSeconds;
                    string buildingLabel = CommanderFactoryCatalog.GetBuildingLabel(order.BuildingKey);
                    SetStatus(
                        $"{CommanderGameAccess.GetUnitLabel(builder)} is building the {buildingLabel} ({order.BuildDuration:0}s).");
                    SyncState(order.Hq);
                    continue;
                }

                // Build speed is the builder's own Repairer rate against the tuned reference (D28).
                order.BuildElapsed += TickIntervalSeconds * CommanderConstructionService.GetBuildSpeedFactor(builder);
                if (order.BuildDuration <= 0f || order.BuildElapsed >= order.BuildDuration)
                {
                    if (!HasBuildingCapRoom(order))
                    {
                        // Cornerstone (U17): a finished construction waits for a building slot instead of
                        // being refused earlier or silently exceeding the cap.
                        continue;
                    }

                    Complete(i, order);
                    continue;
                }

                SyncState(order.Hq);
                continue;
            }

            // Touching the outline means from the outside: a builder that overshot into the footprint is sent back
            // out first, so the building never spawns on top of it. The exit point is chosen once and kept (M11-N,
            // O20) - recomputing it from the moving builder every tick flipped the chosen edge and spun it on the
            // spot - and it is re-issued every tick so a waypoint the game's steering dropped comes straight back.
            if (inside)
            {
                if (!order.HasExitTarget || order.ExitBuilderId != builder.persistentID.Id)
                {
                    order.ExitTarget = CommanderConstructionService.GetFootprintApproachPoint(
                        order.Position.ToLocalPosition(),
                        order.Yaw,
                        order.BuildingKey,
                        builder.transform.position,
                        ExitStandoffMeters);
                    order.ExitBuilderId = builder.persistentID.Id;
                    order.HasExitTarget = true;
                }

                IssueBuildMove(builder, order, order.ExitTarget);
                order.NextReissueAt = Time.unscaledTime + ReissueIntervalSeconds;
                continue;
            }

            // Stuck-builder timeout (M11-L, O14): a builder that has not reached the site in this long is released
            // and the paid order goes back to the waiting list for another free builder. Nothing is refunded (U17)
            // and the site is never dropped - the owner report was a builder pinned for the rest of the match.
            float travelTimeout = CommanderSettings.BuilderTravelTimeoutSeconds;
            if (travelTimeout > 0f && Time.unscaledTime - order.BuilderAssignedAt > travelTimeout)
            {
                SetStatus($"{CommanderGameAccess.GetUnitLabel(builder)} did not reach the site in {travelTimeout:0} s; the build is waiting for another builder.");
                ReleaseBuilder(order);
                ClearBuildTravelMode(builder, order.Hq);
                SyncState(order.Hq);
                continue;
            }

            if (Time.unscaledTime >= order.NextReissueAt)
            {
                order.NextReissueAt = Time.unscaledTime + ReissueIntervalSeconds;
                IssueMove(builder, order);
            }
        }

        AssignWaitingOrders();
    }

    /// <summary>
    /// Pairs free builders with the paid orders that have none yet (M9, owner report): the closest builder/site
    /// pair is assigned first, so a site next to a free builder is served before an older one across the map, and a
    /// builder further than <see cref="CommanderSettings.BuilderAssignRangeMeters"/> from every waiting site is not
    /// sent at all - the order keeps waiting and nothing is refunded (U17). A manual assignment never comes through
    /// here: the player chose that unit.
    /// </summary>
    private static void AssignWaitingOrders()
    {
        handledHqsScratch.Clear();
        for (int i = 0; i < pending.Count; i++)
        {
            FactionHQ? hq = pending[i].Hq;
            if (pending[i].BuilderId != 0u || hq == null || handledHqsScratch.Contains(hq))
            {
                continue;
            }

            handledHqsScratch.Add(hq);
            AssignWaitingOrdersFor(hq);
        }
    }

    private static void AssignWaitingOrdersFor(FactionHQ hq)
    {
        waitingScratch.Clear();
        for (int i = 0; i < pending.Count; i++)
        {
            if (pending[i].BuilderId == 0u && ReferenceEquals(pending[i].Hq, hq))
            {
                waitingScratch.Add(pending[i]);
            }
        }

        if (waitingScratch.Count == 0)
        {
            return;
        }

        float limit = CommanderSettings.BuilderAssignRangeMeters;
        CommanderConstructionService.CollectFreeBuilders(hq, freeBuilderScratch);
        if (freeBuilderScratch.Count == 0)
        {
            NotifyWaiting(waitingScratch, limit);
            return;
        }

        // Every order/builder gap is measured once, then the pairs are taken closest-first. That is what keeps two
        // orders from claiming the same builder and what prefers the near site over the old one.
        buildPairsScratch.Clear();
        for (int i = 0; i < waitingScratch.Count; i++)
        {
            Vector3 site = waitingScratch[i].Position.ToLocalPosition();
            for (int j = 0; j < freeBuilderScratch.Count; j++)
            {
                // The list is collected on this frame, but a unit can still be destroyed in between (a kill
                // resolved earlier in the same frame): a destroyed Unity object compares equal to null here, and
                // its transform access is what threw the per-tick NullReferenceException (owner log).
                if (freeBuilderScratch[j] == null)
                {
                    continue;
                }

                float distance = CommanderGameAccess.HorizontalDistance(freeBuilderScratch[j].transform.position, site);
                if (limit > 0f && distance > limit)
                {
                    continue;
                }

                buildPairsScratch.Add(new BuilderPair { Order = waitingScratch[i], Builder = freeBuilderScratch[j], Distance = distance });
            }
        }

        buildPairsScratch.Sort(static (left, right) => left.Distance.CompareTo(right.Distance));
        for (int i = 0; i < buildPairsScratch.Count; i++)
        {
            BuilderPair pair = buildPairsScratch[i];
            if (pair.Order.BuilderId != 0u || !CommanderBuildOrderService.IsBuilderAvailable(pair.Builder))
            {
                continue;
            }

            pair.Order.BuilderId = pair.Builder.persistentID.Id;
            pair.Order.BuilderAssignedAt = Time.unscaledTime;
            pair.Order.WaitingNotified = false;
            pair.Order.NextReissueAt = Time.unscaledTime + ReissueIntervalSeconds;
            pair.Order.HasExitTarget = false;
            pair.Order.ExitBuilderId = 0u;
            IssueMove(pair.Builder, pair.Order);
            SyncState(hq);
            SetStatus($"{CommanderGameAccess.GetUnitLabel(pair.Builder)} takes over the build.");
        }

        // A site still unserved keeps its paid order waiting (U17) and the player is told once, so an idling build
        // does not look like a bug.
        NotifyWaiting(waitingScratch, limit);
    }

    /// <summary>Tells the player once per order why a paid build order is not being worked on yet.</summary>
    private static void NotifyWaiting(List<Pending> waiting, float limit)
    {
        for (int i = 0; i < waiting.Count; i++)
        {
            Pending order = waiting[i];
            if (order.BuilderId != 0u || order.WaitingNotified)
            {
                continue;
            }

            order.WaitingNotified = true;
            SetStatus(limit > 0f
                ? $"Waiting for a CEV or jackknife within {limit:0} m of a planned building."
                : "Waiting for a free CEV or jackknife.");
        }
    }

    internal static void ResetSession()
    {
        pending.Clear();
        playerHoldUntil.Clear();
        nextOrderId = 1u;
        nextTickAt = 0f;
        statusUntil = 0f;
        statusText = string.Empty;
    }

    internal static void SetStatus(string? text)
    {
        statusText = text ?? string.Empty;
        statusUntil = Time.unscaledTime + 4f;
    }

    private static Unit? ResolveBuilder(Pending order)
    {
        if (!new PersistentID { Id = order.BuilderId }.TryGetUnit(out Unit builder) || builder == null || builder.disabled)
        {
            return null;
        }

        return CommanderConstructionService.IsBuilder(builder) ? builder : null;
    }

    private static bool HasBuildingCapRoom(Pending order)
    {
        if (order.Hq == null || !CommanderStateService.TryGetState(order.Hq, out CommanderState state))
        {
            return false;
        }

        return CommanderCapService.CanAddBuilding(state, out _);
    }

    private static void Complete(int index, Pending order)
    {
        pending.RemoveAt(index);

        // The builder is free again: back to the base game's own travel (M11-N).
        ClearBuildTravelMode(ResolveBuilder(order), order.Hq);
        if (order.Hq != null)
        {
            SyncState(order.Hq);
        }

        string label = CommanderFactoryCatalog.GetBuildingLabel(order.BuildingKey);
        if (!CommanderConstructionService.TrySpawnOrderedBuilding(order.Hq!, order.BuildingKey, order.ProductKey, order.Position, order.Yaw, out string error))
        {
            if (CommanderStateService.TryGetState(order.Hq!, out CommanderState state))
            {
                CommanderEconomyService.Credit(order.Hq!, state, order.Cost, $"refund: {label}");
            }

            SetStatus(error);
        }
    }


    /// <summary>
    /// Sends the builder to the closest point just outside the planned ground footprint on the builder's side. The
    /// factory's centre is inside the area that will be occupied by the building, so aiming at the centre made the
    /// builder drive into the site instead of stopping at its edge.
    ///
    /// <para>Owner report (M11-N, O20): the builder sometimes stopped and spun in place inside the footprint instead
    /// of driving out and starting to build. Two base-game rules in <c>PathfindingAgent</c> cause that when a
    /// builder is sent a destination it cannot simply drive to: <c>Pathfind</c> ignores a destination that is within
    /// 10 m of the previous one (so a re-issue made from the builder's own position is silently dropped), and
    /// <c>GetSteerpoint</c> throws away a lone waypoint that sits behind the hull within 60 m. A builder that had
    /// overshot into the footprint - the exit point now behind it - therefore lost its waypoint and stopped there for
    /// good. The build order now travels on the mod's direct route (<see cref="CommanderDirectPathService"/>, which
    /// writes the waypoint fresh on every issue) and turns the hull toward the destination when it is behind, so
    /// the game's steering always has a waypoint it accepts.</para>
    /// </summary>
    private static void IssueMove(Unit builder, Pending order)
    {
        Vector3 approach = CommanderConstructionService.GetFootprintApproachPoint(
            order.Position.ToLocalPosition(),
            order.Yaw,
            order.BuildingKey,
            builder.transform.position,
            FootprintStandoffMeters);
        IssueBuildMove(builder, order, approach);
    }

    /// <summary>
    /// The common part of a build move: drop any repair job (the build order owns the builder, M11-M), travel straight
    /// at the destination rather than down the road network, and face it when it sits behind the hull (M11-N).
    /// </summary>
    private static void IssueBuildMove(Unit builder, Pending order, Vector3 destination)
    {
        // The build order owns the builder: any repair job the base game's repairer had running is dropped, so the
        // builder drives to the site instead of finishing a repair first (owner report, M11-M).
        Repairer? repairer = builder.GetComponentInChildren<Repairer>(true);
        if (repairer != null)
        {
            CommanderRepairPatches.ClearRepairTarget(repairer);
        }

        // Straight at the site, not down the road network: the base game's pathfinder would route the builder via
        // the nearest road and swallow a re-issue that stays within its 10 m threshold (see IssueMove).
        CommanderDirectPathService.TrySetCrossCountry(builder, order.Hq, true);
        FaceDestination(builder, destination);
        CommanderGameAccess.SetUnitHoldPosition(builder, false);
        CommanderGameAccess.TrySetDestination(builder, destination.ToGlobalPosition());
    }

    /// <summary>
    /// Turns the builder's hull toward the destination when that destination is behind it and closer than the base
    /// game's waypoint-drop window (60 m, <c>PathfindingAgent.GetSteerpoint</c>). The base game's steering has no
    /// reverse, so without this it discards the waypoint and the vehicle just stops where it is; the mod's
    /// <see cref="CommanderFacingService"/> pivots the hull on the spot and the next steering tick drives it off.
    /// </summary>
    private static void FaceDestination(Unit builder, Vector3 destination)
    {
        if (builder is not GroundVehicle vehicle)
        {
            return;
        }

        Vector3 toDestination = destination - vehicle.transform.position;
        toDestination.y = 0f;
        float distance = toDestination.magnitude;
        if (distance < 0.5f || distance > WaypointDropWindowMeters)
        {
            return;
        }

        Vector3 forward = vehicle.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f)
        {
            return;
        }

        if (Vector3.Dot(toDestination / distance, forward.normalized) >= 0f)
        {
            // Already in front: the base game's own steering handles it.
            return;
        }

        float heading = Mathf.Atan2(toDestination.x, toDestination.z) * Mathf.Rad2Deg;
        CommanderFacingService.Begin(builder, heading);
    }

    /// <summary>Ends the build order's own travel handling: back to the base game's road travel and no forced turn.</summary>
    private static void ClearBuildTravelMode(Unit? builder, FactionHQ? hq)
    {
        if (builder == null)
        {
            return;
        }

        CommanderDirectPathService.TrySetCrossCountry(builder, hq, false);
        CommanderFacingService.Stop(builder.persistentID.Id);
    }

    /// <summary>Stops the builder where it is and hands it back to the base game's own travel (constructing, cancel).</summary>
    private static void StopBuilder(Unit builder, FactionHQ? hq)
    {
        CommanderGameAccess.SetUnitHoldPosition(builder, true);
        CommanderGameAccess.GetUnitCommand(builder)?.SetDestination(builder.transform.GlobalPosition(), false);
        ClearBuildTravelMode(builder, hq);
    }

    /// <summary>Mirrors this faction's pending orders into the synced state so clients can see and select them.</summary>
    private static void SyncState(FactionHQ? hq)
    {
        if (hq == null || !CommanderStateService.TryGetState(hq, out CommanderState state))
        {
            return;
        }

        state.PendingBuilds.Clear();
        for (int i = 0; i < pending.Count; i++)
        {
            Pending order = pending[i];
            if (!ReferenceEquals(order.Hq, hq))
            {
                continue;
            }

            state.PendingBuilds.Add(new CommanderPendingBuildEntry
            {
                OrderId = order.OrderId,
                BuildingKey = order.BuildingKey,
                ProductKey = order.ProductKey,
                X = order.Position.x,
                Y = order.Position.y,
                Z = order.Position.z,
                Yaw = order.Yaw,
                Cost = order.Cost,
                BuilderId = order.BuilderId,
                Progress = order.Constructing && order.BuildDuration > 0f
                    ? Mathf.Clamp01(order.BuildElapsed / order.BuildDuration)
                    : -1f,
            });
        }

        state.Revision++;
        CommanderStateService.NotifyChanged(hq);
    }
}
