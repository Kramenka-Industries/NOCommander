using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// What the Commander may build and what his factories may produce, resolved at runtime from the game's own
/// definitions instead of a hard-coded table (D6, D26, D31):
/// <list type="bullet">
/// <item>factory prefabs: <c>factory_tall</c> (Vertical Factory) and <c>factory_large</c> (Large Factory), the two
/// buildings that carry a <see cref="Factory"/> component;</item>
/// <item>fortifications: the four static emplacements (MG, 23mm, ATGM, MANPADS), built by a CEV or jackknife and
/// owned as Commander buildings (D15). The aircraft revetment is a parking shelter, not a ground fortification,
/// so it is not buildable; hull-downs, gabion walls and the pillbox are scenery and are not in the list yet;</item>
/// <item>supply structures (M11-O, owner): the munitions depot (<c>ammoDump</c>, the base game's "Ammo Dump"), the
/// munitions bunker (<c>ammunitionBunker</c>) and a vehicle depot (<c>VehicleDepot1</c>) - the buildings the base
/// game uses to store ammunition and to dispense ground vehicles. The munitions structures arrive stocked (full
/// <see cref="Rearmer"/> capacity and the prefab's warhead load), see <see cref="CommanderSupplyService"/>;</item>
/// <item>products: the faction's own vehicle roster, ground vehicles only - the Commander never produces aircraft,
/// missiles or warheads;</item>
/// <item>nuclear launchers: recognised from the prefab's own weapon stations (<c>WeaponInfo.nuclear</c>), together
/// with the number of warheads one costs (D31).</item>
/// </list>
/// </summary>
internal static class CommanderFactoryCatalog
{
    /// <summary>Factory building keys the Commander may construct (D6).</summary>
    internal static readonly string[] FactoryKeys = { "factory_tall", "factory_large" };

    /// <summary>
    /// Earthworks the builders may raise (D15): the base game's four static emplacements. All of them are
    /// <see cref="Building"/> prefabs in the mission's buildings list, so they spawn through the same Spawner path
    /// as a factory and are destructible, repairable and counted against the building cap. The aircraft revetment
    /// was dropped from the list: it is a parking shelter, not something a ground commander builds (owner).
    /// </summary>
    internal static readonly string[] FortificationKeys =
    {
        "Emplacement1_MG",
        "Emplacement1_23mm",
        "Emplacement1_ATGM",
        "Emplacement1_MANPADS",
    };

    /// <summary>
    /// Supply structures the builders may raise (M11-O, owner report): the two munitions stores and a vehicle depot.
    /// <c>ammoDump</c> is the base game's open "Ammo Dump" (an open stockpile that resupplies units within 300 m),
    /// <c>ammunitionBunker</c> the "Munitions Bunker" (ammunition and nuclear warheads, 300 m resupply) and
    /// <c>VehicleDepot1</c> the "Vehicle Depot" that dispenses ground vehicles (the mod's own depot flow picks a
    /// newly built one up because the base game's <c>VehicleDepot</c> registers itself with the faction on spawn).
    /// </summary>
    internal static readonly string[] SupplyKeys =
    {
        "ammoDump",
        "ammunitionBunker",
        "VehicleDepot1",
    };

    private static readonly Dictionary<string, BuildingDefinition> BuildableByKey = new(System.StringComparer.Ordinal);
    private static bool buildableCacheBuilt;

    /// <summary>
    /// Resolves any buildable building definition (factory or fortification) by its <c>JsonKey</c>. Cached: the
    /// ghost and the build menu call this every frame, and an uncached scan is a full asset walk.
    /// </summary>
    internal static bool TryGetBuildableDefinition(string? key, out BuildingDefinition definition)
    {
        definition = null!;
        if (string.IsNullOrEmpty(key) || (!IsFactoryKey(key) && !IsFortificationKey(key) && !IsSupplyKey(key)))
        {
            return false;
        }

        EnsureBuildableCache();
        if (BuildableByKey.TryGetValue(key!, out definition!))
        {
            return true;
        }

        // Fallback for installations where the asset scan misses a definition the encyclopedia still knows.
        if (Encyclopedia.Lookup != null
            && Encyclopedia.Lookup.TryGetValue(key!, out UnitDefinition unitDefinition)
            && unitDefinition is BuildingDefinition building
            && IsAllowedBuildable(key!, building))
        {
            BuildableByKey[key!] = building;
            definition = building;
            return true;
        }

        return false;
    }

    private static void EnsureBuildableCache()
    {
        if (buildableCacheBuilt)
        {
            return;
        }

        buildableCacheBuilt = true;
        BuildableByKey.Clear();
        BuildingDefinition[] definitions = Resources.FindObjectsOfTypeAll<BuildingDefinition>();
        for (int i = 0; i < definitions.Length; i++)
        {
            BuildingDefinition candidate = definitions[i];
            if (candidate == null)
            {
                continue;
            }

            string candidateKey = CommanderGameAccess.GetDefinitionKey(candidate);
            if (candidateKey.Length > 0
                && !BuildableByKey.ContainsKey(candidateKey)
                && IsAllowedBuildable(candidateKey, candidate))
            {
                BuildableByKey[candidateKey] = candidate;
            }
        }
    }

    private static bool IsAllowedBuildable(string key, BuildingDefinition definition)
    {
        if (definition == null || definition.unitPrefab == null)
        {
            return false;
        }

        if (IsFactoryKey(key))
        {
            return IsFactoryBuilding(definition);
        }

        // Fortifications and supply structures are both base game Building prefabs, so they spawn through the same
        // Spawner path as a factory, are destructible, repairable and count against the building cap (D15).
        return (IsFortificationKey(key) || IsSupplyKey(key)) && definition.unitPrefab.GetComponent<Building>() != null;
    }

    /// <summary>Resolves a factory definition by its <c>JsonKey</c>; false for fortifications and unknown keys.</summary>
    internal static bool TryGetFactoryDefinition(string? key, out BuildingDefinition definition)
    {
        if (!IsFactoryKey(key))
        {
            definition = null!;
            return false;
        }

        return TryGetBuildableDefinition(key, out definition);
    }

    internal static bool IsFactoryKey(string? key)
    {
        return key != null && System.Array.IndexOf(FactoryKeys, key) >= 0;
    }

    internal static bool IsFortificationKey(string? key)
    {
        return key != null && System.Array.IndexOf(FortificationKeys, key) >= 0;
    }

    internal static bool IsSupplyKey(string? key)
    {
        return key != null && System.Array.IndexOf(SupplyKeys, key) >= 0;
    }

    /// <summary>Drops the cached building lookups (called when the scene changes).</summary>
    internal static void ResetCache()
    {
        BuildableByKey.Clear();
        buildableCacheBuilt = false;
        productsCache.Clear();
        productsCacheBuilt = false;
        shipProductsCache.Clear();
        shipProductsCacheBuilt = false;
    }

    /// <summary>True when the prefab carries a <see cref="Factory"/> component, i.e. it can produce units.</summary>
    internal static bool IsFactoryBuilding(BuildingDefinition? definition)
    {
        return definition != null
            && definition.unitPrefab != null
            && definition.unitPrefab.GetComponent<Factory>() != null;
    }

    /// <summary>The factory keys that actually exist in this installation, in display order.</summary>
    internal static List<string> GetAvailableFactoryKeys()
    {
        var keys = new List<string>();
        for (int i = 0; i < FactoryKeys.Length; i++)
        {
            if (TryGetFactoryDefinition(FactoryKeys[i], out _))
            {
                keys.Add(FactoryKeys[i]);
            }
        }

        return keys;
    }

    /// <summary>The fortification keys that actually exist in this installation, in display order.</summary>
    internal static List<string> GetAvailableStructureKeys()
    {
        return CollectAvailable(FortificationKeys);
    }

    /// <summary>The supply-structure keys that actually exist in this installation, in display order (M11-O).</summary>
    internal static List<string> GetAvailableSupplyKeys()
    {
        return CollectAvailable(SupplyKeys);
    }

    private static List<string> CollectAvailable(string[] source)
    {
        var keys = new List<string>();
        for (int i = 0; i < source.Length; i++)
        {
            if (TryGetBuildableDefinition(source[i], out _))
            {
                keys.Add(source[i]);
            }
        }

        return keys;
    }

    /// <summary>Cash the Commander pays to construct any buildable building (D11).</summary>
    internal static float GetBuildCost(string? buildingKey)
    {
        switch (buildingKey)
        {
            case "factory_large":
                return Mathf.Max(0f, CommanderSettings.FactoryCostLarge);
            case "factory_tall":
                return Mathf.Max(0f, CommanderSettings.FactoryCostTall);
            case "Emplacement1_MG":
                return Mathf.Max(0f, CommanderSettings.StructureCostEmplacementMg);
            case "Emplacement1_23mm":
                return Mathf.Max(0f, CommanderSettings.StructureCostEmplacement23mm);
            case "Emplacement1_ATGM":
                return Mathf.Max(0f, CommanderSettings.StructureCostEmplacementAtgm);
            case "Emplacement1_MANPADS":
                return Mathf.Max(0f, CommanderSettings.StructureCostEmplacementManpads);
            case "ammoDump":
                return Mathf.Max(0f, CommanderSettings.StructureCostAmmoDump);
            case "ammunitionBunker":
                return Mathf.Max(0f, CommanderSettings.StructureCostMunitionsBunker);
            case "VehicleDepot1":
                return Mathf.Max(0f, CommanderSettings.StructureCostVehicleDepot);
            default:
                return 0f;
        }
    }

    /// <summary>Short label for a buildable building, e.g. "Vertical Factory" or "23mm AAA Emplacement".</summary>
    internal static string GetBuildingLabel(string? buildingKey)
    {
        if (TryGetBuildableDefinition(buildingKey, out BuildingDefinition definition))
        {
            if (!string.IsNullOrWhiteSpace(definition.unitName))
            {
                return definition.unitName;
            }

            if (!string.IsNullOrWhiteSpace(definition.code))
            {
                return definition.code;
            }
        }

        return buildingKey ?? "Building";
    }

    /// <summary>
    /// The vehicles the Commander may produce: every ground vehicle the game knows (the whole encyclopedia roster),
    /// with the faction's own convoy list folded in. A convoy roster alone is only a handful of types (owner
    /// feedback after UI-2: radar, R9 launchers and most other vehicles were missing), so the encyclopedia is the
    /// source of truth and a convoy entry only guarantees membership. Aircraft, missiles and warheads are never in
    /// the list - only <see cref="VehicleDefinition"/> prefabs carrying a <c>GroundVehicle</c>.
    /// </summary>
    private static readonly List<VehicleDefinition> productsCache = new();
    private static bool productsCacheBuilt;
    private static readonly List<ShipDefinition> shipProductsCache = new();
    private static bool shipProductsCacheBuilt;

    internal static List<VehicleDefinition> GetProducts()
    {
        if (productsCacheBuilt)
        {
            return productsCache;
        }

        productsCacheBuilt = true;
        productsCache.Clear();
        productKeysSeen.Clear();
        var roster = new List<VehicleDefinition>();
        VehicleDefinition[] all = Resources.FindObjectsOfTypeAll<VehicleDefinition>();
        for (int i = 0; i < all.Length; i++)
        {
            VehicleDefinition definition = all[i];
            if (definition == null
                || !CommanderGameAccess.IsSpawnableVehicleDefinition(definition)
                || IsDuplicate(roster, definition))
            {
                continue;
            }

            roster.Add(definition);
        }

        // A convoy type missing from the loaded set would still be producible.
        var convoy = new List<VehicleDefinition>();
        CommanderGameAccess.CollectFactionVehicleDefinitions(convoy);
        for (int i = 0; i < convoy.Count; i++)
        {
            if (!IsDuplicate(roster, convoy[i]))
            {
                roster.Add(convoy[i]);
            }
        }

        roster.Sort(static (left, right) => string.CompareOrdinal(
            CommanderGameAccess.GetDefinitionKey(left),
            CommanderGameAccess.GetDefinitionKey(right)));
        productsCache.AddRange(roster);
        return productsCache;
    }

    /// <summary>
    /// Ships a shipyard (factory_large, D26) may produce: every allowed ship in the encyclopedia's ship list, the
    /// naval counterpart of <see cref="GetProducts"/> (M7).
    /// </summary>
    internal static List<ShipDefinition> GetShipProducts()
    {
        if (shipProductsCacheBuilt)
        {
            return shipProductsCache;
        }

        shipProductsCacheBuilt = true;
        shipProductsCache.Clear();
        Encyclopedia? encyclopedia = Encyclopedia.i;
        if (encyclopedia?.ships != null)
        {
            var seen = new HashSet<string>(System.StringComparer.Ordinal);
            for (int i = 0; i < encyclopedia.ships.Count; i++)
            {
                ShipDefinition definition = encyclopedia.ships[i];
                if (definition == null || !CommanderGameAccess.IsSpawnableShipDefinition(definition))
                {
                    continue;
                }

                string key = CommanderGameAccess.GetDefinitionKey(definition);
                if (key.Length > 0 && seen.Add(key))
                {
                    shipProductsCache.Add(definition);
                }
            }
        }

        shipProductsCache.Sort(static (left, right) => string.CompareOrdinal(
            CommanderGameAccess.GetDefinitionKey(left),
            CommanderGameAccess.GetDefinitionKey(right)));
        return shipProductsCache;
    }

    /// <summary>
    /// Resolves a product for a specific factory: ground vehicles on either factory, ships only on the shipyard
    /// (factory_large, D26).
    /// </summary>
    internal static bool TryResolveProductForFactory(string? factoryKey, string? productKey, out UnitDefinition product)
    {
        product = null!;
        if (!TryGetFactoryDefinition(factoryKey, out _) || string.IsNullOrEmpty(productKey))
        {
            return false;
        }

        if (CommanderGameAccess.TryResolveVehicleDefinition(productKey, out VehicleDefinition vehicle))
        {
            product = vehicle;
            return true;
        }

        if (CommanderGameAccess.TryResolveShipDefinition(productKey, out ShipDefinition ship))
        {
            if (!IsShipyardKey(factoryKey))
            {
                return false;
            }

            product = ship;
            return true;
        }

        return false;
    }

    /// <summary>True when this factory key is the mod shipyard (factory_large, D26).</summary>
    internal static bool IsShipyardKey(string? factoryKey)
    {
        return string.Equals(factoryKey, "factory_large", System.StringComparison.Ordinal);
    }

    private static readonly HashSet<string> productKeysSeen = new(System.StringComparer.Ordinal);

    /// <summary>Same definition (by key): Resources.FindObjectsOfTypeAll can return the same asset twice.</summary>
    private static bool IsDuplicate(List<VehicleDefinition> roster, VehicleDefinition candidate)
    {
        return !productKeysSeen.Add(CommanderGameAccess.GetDefinitionKey(candidate));
    }

    /// <summary>Short label combining type and price, for lists in the UI.</summary>
    internal static string GetProductLabel(UnitDefinition? definition)
    {
        if (definition == null)
        {
            return "Unknown";
        }

        float cost = CommanderProductionRules.GetCost(definition);
        float seconds = CommanderProductionRules.GetSeconds(definition);
        return $"{CommanderGameAccess.GetUnitDefinitionLabel(definition)}  |  {cost:0.#}  |  {seconds:0}s";
    }

    internal static string GetProductLabel(VehicleDefinition? definition)
    {
        return GetProductLabel((UnitDefinition?)definition);
    }

    internal static string GetProductLabel(ShipDefinition? definition)
    {
        return GetProductLabel((UnitDefinition?)definition);
    }

    /// <summary>
    /// Warheads one of these vehicles costs when it is dispensed from a depot (D31), or 0 when it is not a nuclear
    /// launcher. Read from the prefab's own weapon stations, so both the base game's ballistic launcher and any
    /// mod-added nuclear launcher are recognised without a name list.
    /// </summary>
    internal static int GetNuclearWarheadCost(VehicleDefinition? definition)
    {
        if (definition?.unitPrefab == null)
        {
            return 0;
        }

        int warheads = 0;
        Turret[] turrets = definition.unitPrefab.GetComponentsInChildren<Turret>(true);
        for (int i = 0; i < turrets.Length; i++)
        {
            Turret turret = turrets[i];
            if (turret == null)
            {
                continue;
            }

            WeaponStation[] stations = turret.GetWeaponStations();
            if (stations == null)
            {
                continue;
            }

            for (int s = 0; s < stations.Length; s++)
            {
                WeaponStation station = stations[s];
                if (station?.Weapons == null)
                {
                    continue;
                }

                for (int w = 0; w < station.Weapons.Count; w++)
                {
                    Weapon weapon = station.Weapons[w];
                    if (weapon != null && weapon.info != null && weapon.info.nuclear)
                    {
                        warheads += Mathf.Max(1, weapon.GetFullAmmo());
                    }
                }
            }
        }

        return warheads;
    }
}
