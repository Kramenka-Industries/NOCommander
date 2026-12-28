using HarmonyLib;

namespace NuclearOptionCommander;

/// <summary>
/// Keeps the base game's factory output out of the Commander pipeline's way (D7, D39). The base
/// <see cref="Factory.Produce"/> runs once a second and, when a unit completes, hands it to the faction's shared
/// supply (<c>FactionHQ.AddSupplyUnit</c>), which the faction's depots then auto-deploy. A Commander-controlled
/// factory - one he built, or a mission factory he tasked (D10, D27) - must instead feed the Commander reserve, so
/// for exactly those factories the base method is skipped and <see cref="CommanderProductionService"/> does the
/// work. Every other factory in the mission (faction, AI) keeps its normal behaviour: the check is by factory id,
/// not a global disable.
/// </summary>
[HarmonyPatch]
internal static class CommanderFactoryPatches
{
    // Factory.Produce is private, so it is named as a string rather than with nameof.
    [HarmonyPatch(typeof(Factory), "Produce")]
    [HarmonyPrefix]
    private static bool ProducePrefix(Factory __instance)
    {
        try
        {
            if (__instance == null || __instance.attachedUnit == null)
            {
                return true;
            }

            return !CommanderProductionService.IsControlled(__instance.attachedUnit.persistentID.Id);
        }
        catch (System.Exception exception)
        {
            CommanderPlugin.Log.LogWarning($"Commander factory patch failed: {exception.Message}");
            return true;
        }
    }
}
