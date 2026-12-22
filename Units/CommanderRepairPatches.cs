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

    [HarmonyPrefix]
    private static bool SearchForRepairPrefix(Repairer __instance)
    {
        Unit? repairerUnit = AttachedUnitField?.GetValue(__instance) as Unit;
        if (CommanderSamSiteService.IsReservedConstructionJacknife(repairerUnit))
        {
            UnitToRepairField?.SetValue(__instance, null);
            RepairInProgressField?.SetValue(__instance, null);
            return false;
        }

        if (repairerUnit == null
            || CommanderRepairService.Instance?.ShouldUseNearestTarget(repairerUnit) != true
            || LastRepairCheckField == null
            || UnitToRepairField == null
            || RepairInProgressField == null)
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
                || candidate is not IRepairable repairable
                || !repairable.NeedsRepair())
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
