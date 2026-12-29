using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace NuclearOptionCommander;

/// <summary>
/// Cross-country versus road travel for ground vehicles (M11-B, M11-F): a vehicle in <c>directRouteVehicles</c>
/// skips the base game's road pathfinding and drives straight at its destination
/// (<see cref="CommanderDirectPathService.TryApplyShortcut"/>).
///
/// <para>The setting is <b>per order</b>, not per unit (O1, D41): the order queue is the only writer - a normal
/// order drives across country, MOVE FAST travels by the road network - and it clears the setting again when the
/// order ends, so no unit keeps a road mode of its own and there is no button to toggle by hand.</para>
/// </summary>
internal sealed class CommanderDirectPathService
{
    private static readonly FieldInfo? PathfindingUnitField = AccessTools.Field(typeof(PathfindingAgent), "unit");

    private readonly HashSet<GroundVehicle> directRouteVehicles = new();

    internal static CommanderDirectPathService? Instance { get; private set; }

    internal CommanderDirectPathService()
    {
        Instance = this;
    }

    /// <summary>
    /// Whether this unit's travel mode can be set at all: a friendly ground vehicle that is not a trailer (a trailer
    /// is hauled, never drives its own route).
    /// </summary>
    private bool CanConfigure(Unit? unit)
    {
        return unit is GroundVehicle vehicle
            && !vehicle.disabled
            && CommanderGameAccess.IsFriendlyUnit(vehicle, CommanderGameAccess.GetLocalHq())
            && !CommanderGameAccess.IsTrailerVehicleDefinition(vehicle.definition as VehicleDefinition);
    }

    /// <summary>
    /// Transport mode for the order a unit is executing (M11-F): <paramref name="crossCountry"/> true makes it
    /// cut straight across country, false gives it the base game's road network. Returns true when the setting
    /// actually changed. Only the pathfinder mode flips here - the caller writes the destination itself, so the
    /// next pathfinder run already uses the new mode.
    /// </summary>
    internal static bool TrySetCrossCountry(Unit? unit, bool crossCountry)
    {
        if (Instance == null || !Instance.CanConfigure(unit) || unit is not GroundVehicle vehicle)
        {
            return false;
        }

        bool wasCrossCountry = Instance.directRouteVehicles.Contains(vehicle);
        if (wasCrossCountry == crossCountry)
        {
            return false;
        }

        if (crossCountry)
        {
            Instance.directRouteVehicles.Add(vehicle);
        }
        else
        {
            Instance.directRouteVehicles.Remove(vehicle);
        }

        return true;
    }

    internal void ResetSession()
    {
        directRouteVehicles.Clear();
    }

    internal void Deactivate()
    {
        directRouteVehicles.Clear();
    }

    internal static bool TryApplyShortcut(PathfindingAgent pathfinder, GlobalPosition target)
    {
        if (Instance == null
            || PathfindingUnitField?.GetValue(pathfinder) is not GroundVehicle vehicle
            || !Instance.directRouteVehicles.Contains(vehicle))
        {
            return false;
        }

        pathfinder.Shortcut(target);
        return true;
    }
}

[HarmonyPatch(typeof(PathfindingAgent), nameof(PathfindingAgent.Pathfind))]
internal static class CommanderDirectPathPatch
{
    private static bool Prefix(PathfindingAgent __instance, GlobalPosition targetPos)
    {
        return !CommanderDirectPathService.TryApplyShortcut(__instance, targetPos);
    }
}
