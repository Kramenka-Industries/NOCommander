using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NuclearOptionCommander;

[HarmonyPatch(typeof(Repairer), "SearchForRepair")]
internal static class CommanderRepairPatches
{
    private static readonly FieldInfo? AttachedUnitField = AccessTools.Field(typeof(Repairer), "attachedUnit");
    private static readonly FieldInfo? LastRepairCheckField = AccessTools.Field(typeof(Repairer), "lastRepairCheck");
    private static readonly FieldInfo? UnitToRepairField = AccessTools.Field(typeof(Repairer), "unitToRepair");
    private static readonly FieldInfo? RepairInProgressField = AccessTools.Field(typeof(Repairer), "repairInProgress");
    private static readonly FieldInfo? RadiusField = AccessTools.Field(typeof(Repairer), "radius");

    /// <summary>The repairer's own reach in metres (the base game keeps it private); 0 when it cannot be read.</summary>
    internal static float GetRepairRadius(Repairer? repairer)
    {
        return repairer != null && RadiusField?.GetValue(repairer) is float radius && radius > 0f ? radius : 0f;
    }

    /// <summary>
    /// Hands a repairer the structure a player ordered it to repair (M11-V): the target becomes its
    /// <c>unitToRepair</c> and the base game's 30 s search is reset so the next repair tick works on it.
    /// </summary>
    internal static void PinRepairTarget(Repairer? repairer, Unit target)
    {
        if (repairer == null || target == null)
        {
            return;
        }

        UnitToRepairField?.SetValue(repairer, target);
        RepairInProgressField?.SetValue(repairer, null);
        LastRepairCheckField?.SetValue(repairer, Time.timeSinceLevelLoad);
    }

    [HarmonyPrefix]
    private static bool SearchForRepairPrefix(Repairer __instance)
    {
        Unit? repairerUnit = AttachedUnitField?.GetValue(__instance) as Unit;
        if (repairerUnit == null || UnitToRepairField == null || RepairInProgressField == null)
        {
            return true;
        }

        // A structure the player ordered this builder to repair wins over everything else (M11-V): the pin holds
        // while the structure still needs repair, so the base game's own search cannot take the builder off it.
        uint repairerUnitId = repairerUnit.persistentID.Id;
        if (CommanderRepairOrderService.TryGetTarget(repairerUnitId, out Unit pinned))
        {
            // The mod's own damage test: an operational building the base game never flagged as needing repair is
            // still repairable by hand (M11-V revision, O34).
            if (CommanderRepairOrderService.IsDamagedStructure(pinned))
            {
                UnitToRepairField.SetValue(__instance, pinned);
                return false;
            }

            CommanderRepairOrderService.Cancel(repairerUnitId);
        }

        // REPAIR: OFF - the unit never repairs (owner report: a builder should only build). Dropping the target is
        // what stops the base game's Repair() tick, which returns immediately when unitToRepair is null.
        CommanderRepairService? service = CommanderRepairService.Instance;
        if (service != null && !service.IsRepairEnabled(repairerUnit))
        {
            ClearRepairTarget(__instance);
            return false;
        }

        // A builder with a Commander order keeps it: a planned building it is assigned to, or any queued player
        // order. The base game's repair search would otherwise send it off to a damaged structure every 30 s - the
        // site would never be finished and a move order would be overwritten (owner report: the CEV did not follow
        // orders and did not build). Dropping the target also stops a repair that was already running when the
        // order was given.
        if (CommanderBuildOrderService.IsBuilderAssigned(repairerUnit)
            || CommanderWreckService.HasOrder(repairerUnit.persistentID.Id)
            || CommanderOrderQueueService.HasOrders(repairerUnit.persistentID.Id))
        {
            ClearRepairTarget(__instance);
            return false;
        }

        if (service?.ShouldUseNearestTarget(repairerUnit) != true || LastRepairCheckField == null)
        {
            return true;
        }

        IRepairable? activeRepair = RepairInProgressField.GetValue(__instance) as IRepairable;
        if (activeRepair != null && activeRepair.NeedsRepair())
        {
            return false;
        }
        if (activeRepair != null)
        {
            RepairInProgressField.SetValue(__instance, null);
            UnitToRepairField.SetValue(__instance, null);
        }

        float lastCheck = (float)LastRepairCheckField.GetValue(__instance);
        if (Time.timeSinceLevelLoad - lastCheck < 30f)
        {
            return false;
        }
        LastRepairCheckField.SetValue(__instance, Time.timeSinceLevelLoad);

        Unit? previous = UnitToRepairField.GetValue(__instance) as Unit;
        Unit? nearest = FindNearestRepairTarget(repairerUnit);
        if (nearest != null)
        {
            // An operational building the base game never marked repairable is repaired in this mode too (O34).
            CommanderRepairOrderService.EnableBaseRepair(nearest);
        }

        UnitToRepairField.SetValue(__instance, nearest);
        if (nearest != null && !ReferenceEquals(previous, nearest) && repairerUnit is ICommandable commandable)
        {
            GlobalPosition targetPosition = (nearest as IRepairable)?.RepairPosition ?? nearest.GlobalPosition();
            Vector3 direction = targetPosition - repairerUnit.GlobalPosition();
            direction.y = 0f;
            if (direction.sqrMagnitude > 0.01f)
            {
                GlobalPosition waypoint = targetPosition - nearest.maxRadius * 2f * direction.normalized;
                commandable.UnitCommand?.SetDestination(waypoint, playerCommand: false);
            }
        }
        return false;
    }

    internal static void RequestImmediateSearch(Repairer repairer)
    {
        LastRepairCheckField?.SetValue(repairer, Time.timeSinceLevelLoad - 30f);
        UnitToRepairField?.SetValue(repairer, null);
        RepairInProgressField?.SetValue(repairer, null);
    }

    /// <summary>
    /// Drops whatever the repairer is working on, so the base game's <c>Repair()</c> tick returns at once and the
    /// unit is free for its own orders (repair off, or a build order taking the builder over).
    /// </summary>
    internal static void ClearRepairTarget(Repairer repairer)
    {
        if (RepairInProgressField?.GetValue(repairer) != null)
        {
            RepairInProgressField.SetValue(repairer, null);
        }

        if (UnitToRepairField?.GetValue(repairer) != null)
        {
            UnitToRepairField.SetValue(repairer, null);
        }
    }

    /// <summary>
    /// True while the unit's repairer is actually repairing something (a repair in progress on a structure that
    /// still needs it). A builder in this state is not picked for a new build order, so a builder at work keeps its
    /// job (owner: only idle builders should be picked up).
    /// Only the repair in progress counts, not a repair target the base game happens to have picked: the vanilla
    /// search sets a target for any damaged structure within a kilometre every 30 s, which left a builder that was
    /// merely standing near one permanently "busy" and it never took a build order (owner report, M11-M). A unit
    /// set to REPAIR: OFF never counts as repairing at all - that is what lets it be picked for a build order.
    /// </summary>
    internal static bool IsRepairingOrder(Unit? unit)
    {
        if (unit == null || unit.disabled)
        {
            return false;
        }

        // A unit set to REPAIR: OFF (or one that is already tasked to a planned building) has no repair work.
        if (CommanderRepairService.Instance?.IsRepairEnabled(unit) == false
            || CommanderBuildOrderService.IsBuilderAssigned(unit)
            || CommanderWreckService.HasOrder(unit.persistentID.Id)
            || CommanderOrderQueueService.HasOrders(unit.persistentID.Id))
        {
            return false;
        }

        Repairer? repairer = unit.GetComponentInChildren<Repairer>(true);
        if (repairer == null)
        {
            return false;
        }

        return RepairInProgressField?.GetValue(repairer) is IRepairable active && active.NeedsRepair();
    }

    private static Unit? FindNearestRepairTarget(Unit repairerUnit)
    {
        FactionHQ? hq = repairerUnit.NetworkHQ;
        if (hq == null)
        {
            return null;
        }

        Unit? nearest = null;
        float nearestDistance = float.MaxValue;
        foreach (PersistentID id in hq.factionUnits)
        {
            if (!id.TryGetUnit(out Unit candidate)
                || candidate == null
                || !CommanderRepairOrderService.IsDamagedStructure(candidate))
            {
                continue;
            }

            if (candidate is not IRepairable repairable)
            {
                continue;
            }

            GlobalPosition candidatePosition = repairable.RepairPosition;
            float distance = FastMath.SquareDistance(repairerUnit.GlobalPosition(), candidatePosition);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = candidate;
            }
        }
        return nearest;
    }
}
