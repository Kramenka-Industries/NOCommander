using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace NuclearOptionCommander;

/// <summary>
/// Commander artillery ownership (M11-J, O7): the base game's <c>MobileArtilleryAI</c> state machine must not drive
/// or stow a Commander-owned artillery piece. The decision is delegated to
/// <see cref="CommanderArtilleryService.ShouldRunAi"/> so unowned base-game artillery keeps behaving as the game
/// intends.
/// </summary>
[HarmonyPatch(typeof(MobileArtilleryAI), "MobileArtilleryAI_OnInitialize")]
internal static class CommanderArtilleryAiPatch
{
    [HarmonyPrefix]
    private static bool MobileArtilleryAI_OnInitializePrefix(MobileArtilleryAI __instance)
    {
        return CommanderArtilleryService.ShouldRunAi(__instance);
    }
}

/// <summary>
/// The turret's own target search is what fires a piece once its turrets are deployed, so a Commander-owned
/// artillery piece may only acquire a target while it is under a player's attack order (M11-J). FIRE POS assigns
/// its area target itself (M11-K, <see cref="CommanderArtilleryService"/>), which is why the base game's search
/// stays blocked for that order as well: <c>Turret.ChooseTarget</c> broadcasts "no target" whenever it finds
/// nothing in the firing cone, and it would wipe the area target every assessment interval.
/// </summary>
[HarmonyPatch(typeof(Turret), "ChooseTarget")]
internal static class CommanderArtilleryTargetPatch
{
    private static readonly FieldInfo? PotentialTargetsField = AccessTools.Field(typeof(Turret), "potentialTargets");

    [HarmonyPrefix]
    private static bool ChooseTargetPrefix(Turret __instance)
    {
        if (CommanderArtilleryService.AllowsTargetAcquisition(__instance.GetAttachedUnit()))
        {
            return true;
        }

        // The base game clears the candidate list only after it has assessed it; a blocked search has to clear it
        // itself, otherwise detector contacts accumulate for as long as the piece holds fire.
        if (PotentialTargetsField?.GetValue(__instance) is List<Unit> potentialTargets)
        {
            potentialTargets.Clear();
        }

        return false;
    }
}

/// <summary>
/// The second acquisition path: a <c>FireControl</c> distributes targets through
/// <c>Turret.SetTargetFromController</c>. Same rule, so no base-game path can hand a Commander-owned artillery
/// piece a target while it holds fire.
/// </summary>
[HarmonyPatch(typeof(Turret), nameof(Turret.SetTargetFromController))]
internal static class CommanderArtilleryControllerTargetPatch
{
    [HarmonyPrefix]
    private static bool SetTargetFromControllerPrefix(Turret __instance)
    {
        return CommanderArtilleryService.AllowsTargetAcquisition(__instance.GetAttachedUnit());
    }
}
