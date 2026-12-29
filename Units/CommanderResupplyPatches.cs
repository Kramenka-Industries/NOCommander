using HarmonyLib;

namespace NuclearOptionCommander;

/// <summary>
/// Ground logistics resupply policy (M8, D8): the base game creates a rearm mission (and dispatches an ammo truck)
/// from <c>RearmMissionController.RegisterNeedsRearm(Unit requester)</c> whenever a unit asks for rearm. The prefix
/// drops that request when the Commander resupply switch says the unit is not served automatically (only the
/// Commander's units, or nobody at all - manual only). The base game's proximity rearm (a unit standing next to a
/// <c>Rearmer</c> is refilled by <c>ProcessRearmRequest</c>) is a different code path and keeps working, which is
/// exactly the "manual" half of OFF.
/// </summary>
[HarmonyPatch(typeof(RearmMissionController), nameof(RearmMissionController.RegisterNeedsRearm))]
internal static class CommanderResupplyRegisterPatch
{
    private static bool Prefix(Unit requester)
    {
        return CommanderResupplyService.AllowsAutomaticResupply(requester);
    }
}

/// <summary>
/// The other half of the policy: missions created earlier (before the switch was flipped to a stricter mode) are
/// pruned before the mission manager matches them, so flipping the switch to COMMANDER or OFF takes effect within
/// the manager's 10 s tick instead of after the old missions finish.
/// </summary>
[HarmonyPatch(typeof(RearmMissionController), nameof(RearmMissionController.ManageRearmMissions))]
internal static class CommanderResupplyMissionPatch
{
    private static void Prefix(RearmMissionController __instance)
    {
        if (__instance == null || CommanderResupplyService.Mode == CommanderResupplyMode.AllUnits)
        {
            return;
        }

        for (int i = __instance.Missions.Count - 1; i >= 0; i--)
        {
            RearmMissionController.RearmMission mission = __instance.Missions[i];
            if (mission == null || mission.Requester == null || CommanderResupplyService.AllowsAutomaticResupply(mission.Requester))
            {
                continue;
            }

            // Hand the truck back first so the disallowed mission does not keep its rearmer assigned.
            mission.AssignRearmer(null);
            __instance.Missions.RemoveAt(i);
        }
    }
}
