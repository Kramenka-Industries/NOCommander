using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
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
///
/// <para>A structure that still stands is repairable whatever its prefab says (owner report after the M11-V
/// play-test: "make a builder be able to repair still operational buildings too just like units"). The base game
/// only ever repairs a building whose prefab sets <c>repairTime</c> below its non-repairable sentinel: such a
/// building never even subscribes to part damage, so its <c>needsRepair</c> flag stays false and
/// <c>Building.Repair</c> returns at once. The mod decides on its own whether a structure is damaged (any part
/// below full health) and, for a hand-issued repair order, turns the base game's repair on for it at the mod's own
/// pace, restoring the prefab's value when the order ends.</para>
/// </summary>
internal static class CommanderRepairOrderService
{
    /// <summary>How often a builder that is out of range is sent to its repair target again (it may have been moved).</summary>
    private const float DriveReissueSeconds = 6f;

    /// <summary>The base game's <c>Building.repairTime</c> sentinel: at or above it the prefab is not repairable.</summary>
    private const float NonRepairableRepairTime = 999999f;

    /// <summary>Full health of a <see cref="UnitPart"/> (the base game clamps part health to 0..100).</summary>
    private const float FullPartHealth = 100f;

    private static readonly FieldInfo? BuildingRepairTimeField = AccessTools.Field(typeof(Building), "repairTime");
    private static readonly FieldInfo? BuildingNeedsRepairField = AccessTools.Field(typeof(Building), "needsRepair");

    /// <summary>Buildings the mod turned the base game's repair on for, with the prefab's original repair time.</summary>
    private static readonly Dictionary<uint, float> enabledRepairTimes = new();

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

        if (!CommanderGameAccess.IsFriendlyUnit(target, hq) || target is not IRepairable)
        {
            error = "Only a friendly structure can be repaired.";
            return false;
        }

        // The mod's own damage test, not the base game's needsRepair flag: an operational building of a prefab with
        // no repair time is still repairable by hand (and the base game's 30 s "hit too recently" gate does not
        // apply to an order the player gave - a builder ordered onto a burning structure repairs it).
        if (!IsDamagedStructure(target))
        {
            error = "That structure needs no repair.";
            return false;
        }

        EnableBaseRepair(target);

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

    /// <summary>
    /// True when a friendly structure still stands but is damaged: it is something the base game can repair
    /// (<see cref="IRepairable"/>) and either the base game's own flag is set or any of its parts is below full
    /// health. This is the mod's own test - it does not depend on <c>Building.needsRepair</c>, which a prefab with no
    /// repair time never sets, so an operational factory, depot or emplacement is repairable like any unit.
    /// </summary>
    internal static bool IsDamagedStructure(Unit? unit)
    {
        if (unit == null || unit.disabled || unit is not IRepairable repairable)
        {
            return false;
        }

        if (repairable.NeedsRepair())
        {
            return true;
        }

        List<UnitPart>? parts = unit.partLookup;
        if (parts == null)
        {
            return false;
        }

        for (int i = 0; i < parts.Count; i++)
        {
            UnitPart part = parts[i];
            if (part != null && part.hitPoints < FullPartHealth - 0.01f)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Makes the base game's own repair able to heal this structure, whatever its prefab says: the
    /// <c>needsRepair</c> flag is set so <c>Building.Repair</c> proceeds, and a building whose prefab leaves the
    /// non-repairable sentinel is given the mod's repair time (<see cref="CommanderSettings.StructureRepairTimeSeconds"/>)
    /// until the order ends (or for the session in <c>REPAIR: NEAREST</c> mode, which has no pin to end it). Only
    /// ever widens: a repairable prefab keeps its own pace.
    /// </summary>
    internal static void EnableBaseRepair(Unit target)
    {
        if (target is not Building building)
        {
            return;
        }

        uint buildingId = building.persistentID.Id;
        if (BuildingRepairTimeField?.GetValue(building) is float repairTime && repairTime >= NonRepairableRepairTime)
        {
            if (buildingId != 0u && !enabledRepairTimes.ContainsKey(buildingId))
            {
                enabledRepairTimes[buildingId] = repairTime;
            }

            BuildingRepairTimeField.SetValue(building, Mathf.Max(0.1f, CommanderSettings.StructureRepairTimeSeconds));
        }

        if (BuildingNeedsRepairField?.GetValue(building) is false)
        {
            BuildingNeedsRepairField.SetValue(building, true);
        }
    }

    /// <summary>Puts the prefab's own repair time back when the mod was the one that turned repair on.</summary>
    private static void RestoreBaseRepair(Unit? target)
    {
        if (target is not Building building)
        {
            return;
        }

        uint buildingId = building.persistentID.Id;
        if (buildingId == 0u || !enabledRepairTimes.TryGetValue(buildingId, out float repairTime))
        {
            return;
        }

        enabledRepairTimes.Remove(buildingId);
        BuildingRepairTimeField?.SetValue(building, repairTime);
        BuildingNeedsRepairField?.SetValue(building, false);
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
            RestoreBaseRepair(target);
            return false;
        }

        return true;
    }

    /// <summary>Drops the repair order of a builder (it was given another order, or the structure is done).</summary>
    internal static void Cancel(uint builderId)
    {
        if (!ordersByBuilder.TryGetValue(builderId, out RepairOrder? order))
        {
            return;
        }

        ordersByBuilder.Remove(builderId);
        if (new PersistentID { Id = order.TargetId }.TryGetUnit(out Unit target) && target != null)
        {
            RestoreBaseRepair(target);
        }
    }

    internal static void ResetSession()
    {
        ordersByBuilder.Clear();
        enabledRepairTimes.Clear();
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
                || !IsDamagedStructure(target))
            {
                ordersByBuilder.Remove(builderId);
                RestoreBaseRepair(target);
                continue;
            }

            // The base game's repair flag can be cleared between two repair ticks (a structure that was only
            // briefly damaged): a pinned order keeps the base game's repair able to run on it.
            EnableBaseRepair(target);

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

        // The base game's own stop distance is two structure radii short of the repair position; clamped to the
        // repairer's reach so the point really is inside the radius the healing pass checks (a large structure whose
        // two radii exceed the reach would otherwise leave the builder parked out of range).
        float stopDistance = target.maxRadius * 2f;
        if (radius > 0f)
        {
            stopDistance = Mathf.Clamp(stopDistance, 1f, radius * 0.9f);
        }

        GlobalPosition waypoint = repairPosition - stopDistance * direction.normalized;
        CommanderGameAccess.SetUnitHoldPosition(builder, false);
        if (builder is ICommandable commandable)
        {
            commandable.UnitCommand?.SetDestination(waypoint, playerCommand: false);
        }
    }
}
