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

    /// <summary>How close the builder's centre has to get to the footprint outline to start building.</summary>
    private const float OutlineTouchToleranceMeters = 10f;

    /// <summary>How far outside the outline the builder is sent to; the arrangement is a touch, not a collision.</summary>
    private const float FootprintStandoffMeters = 6f;

    /// <summary>How often the move order is re-issued so a drifted builder comes back.</summary>
    private const float ReissueIntervalSeconds = 4f;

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
    }

    private static readonly List<Pending> pending = new();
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
    /// True when the builder may be picked up for a build order: he is not tasked to another pending order and has
    /// no repair job in hand. A builder finishing his build or idling after a drive is available again; a builder
    /// the player manually sent to a site stays pinned to it until that build finishes.
    /// </summary>
    internal static bool IsBuilderAvailable(Unit? builder, uint exceptOrderId = 0u)
    {
        return builder != null
            && !builder.disabled
            && CommanderConstructionService.IsBuilder(builder)
            && !IsBuilderAssigned(builder, exceptOrderId)
            && !CommanderRepairPatches.IsRepairingOrder(builder);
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
                StopBuilder(builder);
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
                error = "No free CEV or jackknife available to build.";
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
                        other.Constructing = false;
                    }
                }
            }

            order.BuilderId = builder.persistentID.Id;
            order.NextReissueAt = Time.unscaledTime + ReissueIntervalSeconds;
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
                // No builder yet (or the previous one died): keep the paid order queued and pick the first free
                // builder that appears.
                order.BuilderId = 0u;
                order.Constructing = false;
                Reassign(order);
                continue;
            }

            float distance = CommanderConstructionService.HorizontalDistanceToFootprint(
                order.Position.ToLocalPosition(),
                order.Yaw,
                order.BuildingKey,
                builder.transform.position,
                out bool inside);
            bool atSite = !inside && distance <= OutlineTouchToleranceMeters;
            if (atSite)
            {
                if (!order.Constructing)
                {
                    order.Constructing = true;
                    StopBuilder(builder);
                    order.NextReissueAt = Time.unscaledTime + ReissueIntervalSeconds;
                    string buildingLabel = CommanderFactoryCatalog.GetBuildingLabel(order.BuildingKey);
                    SetStatus(
                        $"{CommanderGameAccess.GetUnitLabel(builder)} is building the {buildingLabel} ({order.BuildDuration:0}s).");
                    SyncState(order.Hq);
                    continue;
                }

                order.BuildElapsed += TickIntervalSeconds;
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
            // out first, so the building never spawns on top of it.
            if (inside)
            {
                IssueMove(builder, order);
                order.NextReissueAt = Time.unscaledTime + ReissueIntervalSeconds;
                continue;
            }

            if (Time.unscaledTime >= order.NextReissueAt)
            {
                order.NextReissueAt = Time.unscaledTime + ReissueIntervalSeconds;
                IssueMove(builder, order);
            }
        }
    }

    internal static void ResetSession()
    {
        pending.Clear();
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

    private static bool Reassign(Pending order)
    {
        if (order.Hq == null
            || order.BuilderId != 0u
            || !CommanderConstructionService.TryFindNearestBuilder(order.Hq, order.Position.ToLocalPosition(), out Unit builder, out _))
        {
            return false;
        }

        order.BuilderId = builder.persistentID.Id;
        order.NextReissueAt = Time.unscaledTime + ReissueIntervalSeconds;
        IssueMove(builder, order);
        SyncState(order.Hq);
        SetStatus($"{CommanderGameAccess.GetUnitLabel(builder)} takes over the build.");
        return true;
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
    /// </summary>
    private static void IssueMove(Unit builder, Pending order)
    {
        Vector3 centre = order.Position.ToLocalPosition();
        Vector3 approach = CommanderConstructionService.GetFootprintApproachPoint(
            centre,
            order.Yaw,
            order.BuildingKey,
            builder.transform.position,
            FootprintStandoffMeters);
        CommanderGameAccess.SetUnitHoldPosition(builder, false);
        CommanderGameAccess.TrySetDestination(builder, approach.ToGlobalPosition());
    }

    private static void StopBuilder(Unit builder)
    {
        CommanderGameAccess.SetUnitHoldPosition(builder, true);
        CommanderGameAccess.GetUnitCommand(builder)?.SetDestination(builder.transform.GlobalPosition(), false);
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
