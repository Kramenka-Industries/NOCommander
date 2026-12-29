using System.Reflection;
using HarmonyLib;

namespace NuclearOptionCommander;

/// <summary>
/// Records which unit a wreck belongs to and what it is worth (M13, D51). The base game's
/// <c>GroundVehicle.SpawnWreckage</c> instantiates the wreckage prefab without keeping a reference to it, so the
/// postfix notes the vehicle's definition and price here and <see cref="CommanderWreckService"/>'s wreck list sweep
/// matches the record to the wreck the game just added. Runs on every peer (wreckage is spawned locally on both
/// sides).
/// </summary>
[HarmonyPatch(typeof(GroundVehicle), "SpawnWreckage")]
internal static class CommanderWreckSpawnPatch
{
    private static void Postfix(GroundVehicle __instance)
    {
        try
        {
            CommanderWreckService.NoteWreckSpawn(__instance);
        }
        catch (System.Exception exception)
        {
            CommanderPlugin.Log.LogWarning($"Commander wreck: spawn note failed: {exception.Message}");
        }
    }
}

/// <summary>
/// The base game's <c>WreckCollector</c> sends a unit off on its own to the nearest wreck within a kilometre and
/// collects it for faction score. For a Commander-owned unit that loop is parked (the same way the artillery AI was
/// parked in M11-J): the player's own salvage order decides which wreck a builder recycles and when, and the
/// collector must not drive a builder off or consume a wreck first (M13, D51). Unowned units keep the behaviour.
/// </summary>
[HarmonyPatch(typeof(WreckCollector), "UpdateState")]
internal static class CommanderWreckCollectorPatch
{
    private static readonly FieldInfo? AttachedUnitField = AccessTools.Field(typeof(WreckCollector), "attachedUnit");

    private static bool Prefix(WreckCollector __instance)
    {
        try
        {
            Unit? unit = AttachedUnitField?.GetValue(__instance) as Unit;
            if (unit == null || unit.disabled || unit.persistentID.Id == 0u)
            {
                return true;
            }

            return !CommanderOwnershipService.TryGetOwner(unit.persistentID.Id, out _);
        }
        catch (System.Exception exception)
        {
            CommanderPlugin.Log.LogWarning($"Commander wreck: collector patch failed: {exception.Message}");
            return true;
        }
    }
}
