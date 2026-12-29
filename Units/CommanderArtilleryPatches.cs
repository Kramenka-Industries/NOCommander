using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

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

/// <summary>
/// The lobbed shot of a Commander artillery piece (M11-M, owner report): the base game's aim solver shoots flat
/// unless the prefab's artillery flag and its alternating high-trajectory switch happen to line up, and the turret
/// refuses to fire while terrain blocks the line of fire - so FIRE POS behind a hill never shot. The prefix hands
/// the turret the steep ballistic arc (45 degrees or more) instead; everything else about the aim and the shot
/// stays the base game's own. Unowned artillery and every non-artillery turret keep the base game's aim.
/// </summary>
[HarmonyPatch(typeof(AimSolver), nameof(AimSolver.GetAimVector))]
internal static class CommanderArtilleryHighAnglePatch
{
    [HarmonyPrefix]
    private static bool GetAimVectorPrefix(AimSolver? __instance, ref float targetRange, ref Vector3 __result)
    {
        if (!CommanderArtilleryService.TryGetHighAngleAim(__instance, out Vector3 direction, out float range))
        {
            return true;
        }

        __result = direction;
        targetRange = range;
        return false;
    }
}
