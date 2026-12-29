using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Stocking a Commander-built supply structure (M11-O, owner report: "the munitions depots/bunkers should start with
/// max ammo when built").
///
/// <para>In the base game a building's supply is two separate pieces of state: a <see cref="Rearmer"/> carries the
/// conventional ammunition as a mass budget (<c>Rearmer.Capacity</c>, updated on clients through
/// <c>Unit.RpcUpdateRearmerCapacity</c>) and a <see cref="WarheadStorage"/> carries nuclear warheads
/// (<c>WarheadStorage.number</c>, a synced field). A freshly spawned building inherits whatever the prefab was saved
/// with, and the mod does not rely on that: right after the spawn the service sets every rearmer to its own maximum
/// capacity (<c>Rearmer.GetMaxCapacity</c>, the prefab's value taken in <c>Awake</c>) and every warhead storage to
/// the prefab's saved warhead count, so a built munitions depot or bunker always starts full - host and clients
/// alike.</para>
/// </summary>
internal static class CommanderSupplyService
{
    /// <summary>
    /// Server: fills a freshly spawned Commander supply structure. Called from the building spawn right after
    /// <c>Spawner.SpawnBuilding</c> has run, so the components already exist and the sync fields are live.
    /// </summary>
    internal static void FillOnBuild(Unit? building, UnitDefinition? definition)
    {
        if (building == null)
        {
            return;
        }

        Rearmer[] rearmers = building.GetComponentsInChildren<Rearmer>(true);
        for (int i = 0; i < rearmers.Length; i++)
        {
            Rearmer? rearmer = rearmers[i];
            if (rearmer == null)
            {
                continue;
            }

            float max = rearmer.GetMaxCapacity();
            if (max <= 0f)
            {
                continue;
            }

            // The base game has no "refill to max" call, so the capacity is written directly and broadcast with the
            // game's own RPC - the same pair RefillOtherRearmer uses (local set + RpcUpdateRearmerCapacity).
            rearmer.SetCapacity(max);
            if (building.IsServer)
            {
                building.RpcUpdateRearmerCapacity(max);
            }
        }

        WarheadStorage[] storages = building.GetComponentsInChildren<WarheadStorage>(true);
        for (int i = 0; i < storages.Length; i++)
        {
            WarheadStorage? storage = storages[i];
            if (storage == null)
            {
                continue;
            }

            int maxWarheads = GetPrefabWarheads(definition, storage);
            if (maxWarheads > 0 && storage.GetNumber() != maxWarheads)
            {
                // Networknumber is the synced setter: the change is replicated on the next network tick.
                storage.Networknumber = maxWarheads;
            }
        }

        if (rearmers.Length > 0 || storages.Length > 0)
        {
            int ammo = rearmers.Length > 0 ? Mathf.RoundToInt(rearmers[0].Capacity) : 0;
            CommanderPlugin.Log.LogInfo(
                $"Commander supply: {CommanderGameAccess.GetUnitLabel(building)} stocked - "
                + $"{ammo} ammo capacity, {storages.Length} warhead storage(s).");
        }
    }

    /// <summary>
    /// The warhead count the prefab was saved with: read from the definition's prefab, so it does not matter what
    /// the spawned instance carries at that moment. Falls back to the instance's own value when the prefab cannot
    /// be read (0 = the building has no warhead storage of its own).
    /// </summary>
    private static int GetPrefabWarheads(UnitDefinition? definition, WarheadStorage instance)
    {
        if (definition?.unitPrefab != null)
        {
            WarheadStorage prefabStorage = definition.unitPrefab.GetComponentInChildren<WarheadStorage>(true);
            if (prefabStorage != null)
            {
                return prefabStorage.GetNumber();
            }
        }

        return instance.GetNumber();
    }
}
