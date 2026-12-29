using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// A builder ordered by hand onto a damaged friendly structure (M11-V, owner request: "if the player right clicks a
/// builder onto a friendly unit the builder should repair it slowly"). The base game's <c>Repairer</c> already
/// repairs damaged <see cref="Building"/>s, but it picks the target itself every 30 s and the mod blocks that search
/// while the builder has a Commander order (M11-M: a builder must not wander off a build or a move). So a
/// right-click on a damaged structure pins that structure as the builder's repair target: the repairer keeps it as
/// its <c>unitToRepair</c>, the builder drives to it, and the base game's own repair tick (one pass every five
/// seconds) does the slow work.
///
/// <para>Server only, like the base game's repairer itself. The pin lives here and <see cref="CommanderRepairPatches"/>
/// hands it to the repairer, so the repair rate stays the base game's own.</para>
/// </summary>
internal static class CommanderRepairOrderService
{
    /// <summary>How often a builder that is out of range is sent to its repair target again (it may have been moved).</summary>
    private const float DriveReissueSeconds = 6f;

    private sealed class RepairOrder
    {
        internal uint BuilderId;
        internal uint TargetId;
        internal float NextDriveAt;
    }

    private static readonly Dictionary<uint, RepairOrder> ordersByBuilder = new();
    private static readonly List<uint> scratch = new();
    private static float nextTickAt;
    private static float statusUntil;
    private static string statusText = string.Empty;

    /// <summary>Short status line for the HUD, the same way the build and depot services report a refusal.</summary>
    internal static string StatusText => Time.unscaledTime <= statusUntil ? statusText : string.Empty;

    internal static void SetStatus(string? text)
    {
        statusText = text ?? string.Empty;
        statusUntil = Time.unscaledTime + 4f;
    }

    /// <summary>
    /// Server: order a builder to repair one damaged friendly structure. Anything the builder was doing is dropped:
    /// the pin replaces its orders, a build assignment and a disband drive (a player order wins, M11-L).
    /// </summary>
    internal static bool TryAssign(FactionHQ hq, uint builderId, uint targetId, out string error)
    {
        if (hq == null || hq.faction == null)
        {
            error = "No faction.";
            return false;
        }

        if (builderId == 0u || !new PersistentID { Id = builderId }.TryGetUnit(out Unit builder) || builder == null || builder.disabled)
        {
            error = "No builder selected.";
            return false;
        }

        if (!CommanderGameAccess.IsFriendlyUnit(builder, hq) || !CommanderConstructionService.IsBuilder(builder))
        {
            error = "That unit cannot repair.";
            return false;
        }

        if (targetId == 0u || !new PersistentID { Id = targetId }.TryGetUnit(out Unit target) || target == null || target.disabled)
        {
            error = "Nothing to repair there.";
            return false;
        }

        if (!CommanderGameAccess.IsFriendlyUnit(target, hq) || target is not IRepairable repairable)
        {
            error = "Only a friendly structure can be repaired.";
            return false;
        }

        if (!repairable.NeedsRepair())
        {
            error = "That structure needs no repair.";
            return false;
        }

        // A building damaged moments ago is not repairable yet (the base game waits 30 s so it cannot be
        // permanently healed under fire); the same gate applies to a hand-issued order.
        if (target is Building building && !building.IsRepairable())
        {
            error = "That structure was hit too recently to be repaired.";
            return false;
        }

        CommanderOrderQueueService.TryClearOrders(hq, new[] { builderId }, out _);
        CommanderBuildOrderService.ReleaseBuilderForUnit(builderId, holdForPlayer: true);
        CommanderDisbandService.CancelDisband(builderId);
        CommanderDisbandService.CancelDestroy(builderId);

        ordersByBuilder[builderId] = new RepairOrder
        {
            BuilderId = builderId,
            TargetId = targetId,
            NextDriveAt = 0f,
        };

        Repairer? repairer = builder.GetComponentInChildren<Repairer>(true);
        if (repairer != null)
        {
            // Make the base game's repair tick pick the pinned target up now instead of at its next 30 s search.
            CommanderRepairPatches.PinRepairTarget(repairer, target);
        }

        Drive(builder, target, repairer, 0f);
        CommanderPlugin.Log.LogInfo(
            $"Commander repair: {CommanderGameAccess.GetUnitLabel(builder)} repairs "
            + $"{CommanderGameAccess.GetUnitLabel(target)}.");
        error = string.Empty;
        return true;
    }

    /// <summary>True while the builder holds a hand-issued repair order (it is busy, not a free builder).</summary>
    internal static bool HasOrder(uint builderId)
    {
        return builderId != 0u && ordersByBuilder.ContainsKey(builderId);
    }

    /// <summary>The structure this builder was ordered to repair, if the order is still valid.</summary>
    internal static bool TryGetTarget(uint builderId, out Unit target)
    {
        target = null!;
        if (builderId == 0u || !ordersByBuilder.TryGetValue(builderId, out RepairOrder? order))
        {
            return false;
        }

        if (!new PersistentID { Id = order.TargetId }.TryGetUnit(out target) || target == null || target.disabled)
        {
            ordersByBuilder.Remove(builderId);
            return false;
        }

        return true;
    }

    /// <summary>Drops the repair order of a builder (it was given another order, or the structure is done).</summary>
    internal static void Cancel(uint builderId)
    {
        ordersByBuilder.Remove(builderId);
    }

    internal static void ResetSession()
    {
        ordersByBuilder.Clear();
        scratch.Clear();
        nextTickAt = 0f;
        statusUntil = 0f;
        statusText = string.Empty;
    }

    /// <summary>
    /// Server tick: drops orders whose builder or structure is gone, or whose structure no longer needs repair, and
    /// keeps a builder that is out of range driving toward its target.
    /// </summary>
    internal static void Tick()
    {
        if (ordersByBuilder.Count == 0 || Time.unscaledTime < nextTickAt)
        {
            return;
        }

        nextTickAt = Time.unscaledTime + 0.5f;

        scratch.Clear();
        scratch.AddRange(ordersByBuilder.Keys);
        for (int i = 0; i < scratch.Count; i++)
        {
            uint builderId = scratch[i];
            if (!ordersByBuilder.TryGetValue(builderId, out RepairOrder? order))
            {
                continue;
            }

            if (!new PersistentID { Id = builderId }.TryGetUnit(out Unit builder) || builder == null || builder.disabled)
            {
                ordersByBuilder.Remove(builderId);
                continue;
            }

            if (!new PersistentID { Id = order.TargetId }.TryGetUnit(out Unit target)
                || target == null
                || target.disabled
                || target is not IRepairable repairable
                || !repairable.NeedsRepair())
            {
                ordersByBuilder.Remove(builderId);
                continue;
            }

            Repairer? repairer = builder.GetComponentInChildren<Repairer>(true);
            if (repairer == null)
            {
                ordersByBuilder.Remove(builderId);
                continue;
            }

            Drive(builder, target, repairer, DriveReissueSeconds);
        }
    }

    /// <summary>
    /// Sends a builder that is out of its repairer's range toward the structure the way the base game's own repair
    /// search does: a point one structure radius short of the repair position, on the builder's side.
    /// </summary>
    private static void Drive(Unit builder, Unit target, Repairer? repairer, float intervalSeconds)
    {
        if (intervalSeconds > 0f && ordersByBuilder.TryGetValue(builder.persistentID.Id, out RepairOrder? order))
        {
            if (Time.unscaledTime < order.NextDriveAt)
            {
                return;
            }

            order.NextDriveAt = Time.unscaledTime + intervalSeconds;
        }

        GlobalPosition repairPosition = (target as IRepairable)?.RepairPosition ?? target.GlobalPosition();
        float radius = CommanderRepairPatches.GetRepairRadius(repairer);
        if (FastMath.InRange(repairPosition, builder.GlobalPosition(), radius))
        {
            // In range: the base game's repair tick does the rest and the builder stays where its destination left
            // it (no hold is forced, so the builder is free again the moment the repair order ends).
            return;
        }

        Vector3 direction = repairPosition - builder.GlobalPosition();
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.01f)
        {
            return;
        }

        GlobalPosition waypoint = repairPosition - target.maxRadius * 2f * direction.normalized;
        CommanderGameAccess.SetUnitHoldPosition(builder, false);
        if (builder is ICommandable commandable)
        {
            commandable.UnitCommand?.SetDestination(waypoint, playerCommand: false);
        }
    }
}
