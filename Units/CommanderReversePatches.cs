using System.Reflection;
using HarmonyLib;
using NuclearOption.Jobs;

namespace NuclearOptionCommander;

/// <summary>
/// M16-A (O46): the reversing hook. <c>GroundVehicle.UpdateJobFields</c> runs on the main thread just before the
/// ground-vehicle job is scheduled, so a postfix can arm the job's own reverse input (<c>reverseTimer</c>) and clear
/// the stationary latch for a unit the mod is backing up. The fields are written through the native job block
/// (<c>PtrAllocation&lt;GroundVehicleFields&gt;</c>), the same data the job reads.
/// </summary>
[HarmonyPatch(typeof(GroundVehicle), nameof(GroundVehicle.UpdateJobFields))]
internal static class CommanderReversePatch
{
    internal static readonly FieldInfo? JobFieldsField = AccessTools.Field(typeof(GroundVehicle), "JobFields");
    private static float nextFailureLogAt;

    private static void Postfix(GroundVehicle __instance)
    {
        try
        {
            CommanderReverseService.PrepareJobFields(__instance);
        }
        catch (System.Exception exception)
        {
            if (UnityEngine.Time.unscaledTime >= nextFailureLogAt)
            {
                nextFailureLogAt = UnityEngine.Time.unscaledTime + 10f;
                CommanderPlugin.Log.LogWarning($"Commander REVERSE job-field hook failed: {exception}");
            }
        }
    }
}
