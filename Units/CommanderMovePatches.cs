using HarmonyLib;
using NuclearOption.Networking;

namespace NuclearOptionCommander;

/// <summary>
/// Observes every destination the server applies to a unit (<c>UnitCommand.ServerSetDestination</c> writes the
/// current command and then invokes the unit's <c>ProcessSetDestination</c> delegate). Two readers hang off it: the
/// move service remembers the player's destination for the MOVE marker, and the order queue learns that somebody
/// else took the unit so it can drop its queue (M11-A).
/// </summary>
[HarmonyPatch(typeof(UnitCommand), "ServerSetDestination")]
internal static class CommanderMoveDestinationPatch
{
    private static void Postfix(UnitCommand __instance, GlobalPosition waypoint, Player player)
    {
        // The queue is faction state, not local UI state: it keeps running while the local player is out of the
        // Commander mode (another player may command this faction), so the queue is told about every destination
        // and decides for itself whether the unit has a queue to drop.
        if (__instance.GetComponent<Unit>() is Unit unit)
        {
            CommanderOrderQueueService.NotifyDestinationApplied(unit, waypoint, player);
        }

        if (CommanderPlugin.Instance?.IsCommanderModeActive == true)
        {
            CommanderMoveService.NotifyPlayerDestination(__instance, waypoint, player);
        }
    }
}
