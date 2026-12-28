using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// What a unit costs and how long it takes to produce, in one place (D32, D7). Cost is the definition's own
/// <c>value</c> times a multiplier, because the base game already prices every vehicle in that unit. Time is a
/// per-category table instead of the base game's 900 s default, because the Commander is a player, not a mission
/// prop. A per-definition override is a later refinement: the lookup is a single method, so it can gain one
/// without touching callers.
/// </summary>
internal static class CommanderProductionRules
{
    /// <summary>Cash to charge for producing one of these, or 0 when the definition has no value.</summary>
    internal static float GetCost(UnitDefinition? definition)
    {
        if (definition == null)
        {
            return 0f;
        }

        return Mathf.Max(0f, definition.value * Mathf.Max(0f, CommanderSettings.ProductionCostMultiplier));
    }

    internal static float GetCost(VehicleDefinition? definition)
    {
        return GetCost((UnitDefinition?)definition);
    }

    internal static float GetCost(ShipDefinition? definition)
    {
        return GetCost((UnitDefinition?)definition);
    }

    /// <summary>Seconds a factory needs to produce one of these, from its category table (D32).</summary>
    internal static float GetSeconds(UnitDefinition? definition)
    {
        if (definition is ShipDefinition)
        {
            return Mathf.Max(1f, CommanderSettings.ProductionTimeShip * Mathf.Max(0f, CommanderSettings.ProductionTimeMultiplier));
        }

        return Mathf.Max(1f, GetCategorySeconds(CommanderGameAccess.GetVehicleCategoryLabel(definition as VehicleDefinition))
            * Mathf.Max(0f, CommanderSettings.ProductionTimeMultiplier));
    }

    internal static float GetSeconds(VehicleDefinition? definition)
    {
        return GetSeconds((UnitDefinition?)definition);
    }

    internal static float GetSeconds(ShipDefinition? definition)
    {
        return GetSeconds((UnitDefinition?)definition);
    }

    /// <summary>Category label -> seconds, kept separate so the table is readable in one place.</summary>
    private static float GetCategorySeconds(string category)
    {
        switch (category)
        {
            case "Truck":
                return CommanderSettings.ProductionTimeTruck;
            case "Trailer":
                return CommanderSettings.ProductionTimeTruck;
            case "UGV":
                return CommanderSettings.ProductionTimeLightVehicle;
            case "Light Vehicle":
                return CommanderSettings.ProductionTimeLightVehicle;
            case "AFV":
                return CommanderSettings.ProductionTimeAfv;
            case "MBT":
                return CommanderSettings.ProductionTimeMbt;
            case "Artillery":
            case "IR SAM":
            case "Radar SAM":
            case "Radar":
                return CommanderSettings.ProductionTimeArtillerySam;
            case "AAA":
                return CommanderSettings.ProductionTimeArtillerySam;
            default:
                return CommanderSettings.ProductionTimeAfv;
        }
    }
}
