using HarmonyLib;

namespace NuclearOptionCommander;

[HarmonyPatch(typeof(UnitCommand), nameof(UnitCommand.SetDestination))]
internal static class CommanderMobileEmplacementDestinationPatch
{
    // Throttle for the failure path: the prefix runs for every AI destination order, so an
    // exception here must not turn into a per-frame log flood.
    private const float FailureLogIntervalSeconds = 10f;
    private static float nextFailureLogAt;

    private static bool Prefix(UnitCommand? __instance)
    {
        try
        {
            return !CommanderMobileEmplacementService.ShouldBlockDestination(__instance);
        }
        catch (System.Exception exception)
        {
            // A throwing prefix skips the vanilla SetDestination entirely and strands the unit
            // (RearmVehicleAI.LeaveDepot leaves vehicles without a destination). Fail open.
            if (UnityEngine.Time.unscaledTime >= nextFailureLogAt)
            {
                nextFailureLogAt = UnityEngine.Time.unscaledTime + FailureLogIntervalSeconds;
                CommanderPlugin.Log.LogWarning($"Commander destination patch failed: {exception}");
            }

            return true;
        }
    }
}
