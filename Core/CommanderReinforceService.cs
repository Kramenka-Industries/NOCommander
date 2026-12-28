using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The client half of quick reinforce (UI-3): pick a reserve unit, then click a world point. The order is a normal
/// dispense at the friendly depot nearest the target plus a move order to the point, sent as one
/// <c>QuickReinforce</c> intent and finished on the server when the unit actually spawns
/// (<see cref="CommanderDepotService.TryQuickReinforce"/>). Client-side targeting state only.
/// </summary>
internal sealed class CommanderReinforceService
{
    internal static CommanderReinforceService? Instance { get; private set; }

    private string unitKey = string.Empty;
    private bool clickArmed;
    private float targetStartedAt;

    internal CommanderReinforceService()
    {
        Instance = this;
    }

    /// <summary>True while the player is picking the destination point for a reserved unit.</summary>
    internal bool IsAwaitingTarget => unitKey.Length > 0;

    internal string UnitKey => unitKey;

    internal void BeginTargeting(string key)
    {
        bool isVehicle = CommanderGameAccess.TryResolveVehicleDefinition(key, out _);
        bool isShip = !isVehicle && CommanderGameAccess.TryResolveShipDefinition(key, out _);
        if (string.IsNullOrEmpty(key) || (!isVehicle && !isShip))
        {
            CommanderDepotService.SetStatus("That unit is not in the reserve.");
            return;
        }

        unitKey = key;
        clickArmed = false;
        targetStartedAt = Time.unscaledTime;
        string label = CommanderGameAccess.TryResolveProducibleDefinition(key, out UnitDefinition definition)
            ? CommanderGameAccess.GetUnitDefinitionLabel(definition)
            : key;
        CommanderDepotService.SetStatus(isShip
            ? $"Pick a water rally point for the {label}. It enters at our sea spawn point on the map edge farthest from the enemy. RMB or ESC cancels."
            : $"Pick a world point for the {label}. RMB or ESC cancels.");
    }

    internal void Cancel()
    {
        unitKey = string.Empty;
        clickArmed = false;
    }

    /// <summary>
    /// A release must follow a fresh press that happened *after* target mode began: the click that picked the
    /// unit card in the reinforce panel ends with a mouse-up that would otherwise place the target immediately.
    /// </summary>
    internal void Tick()
    {
        if (!IsAwaitingTarget)
        {
            clickArmed = false;
            return;
        }

        if (CommanderSettings.PrimaryAction.IsDown())
        {
            clickArmed = true;
        }
    }

    internal bool ClickArmed => clickArmed;

    /// <summary>Left click while awaiting a target: send the dispense + move order at the raycast ground point.</summary>
    internal bool TryConfirmFromScreen(Vector2 screenPosition)
    {
        if (!IsAwaitingTarget || !clickArmed)
        {
            return false;
        }

        clickArmed = false;
        string key = unitKey;
        if (CommanderGameAccess.TryResolveShipDefinition(key, out _))
        {
            if (!CommanderGameAccess.TryRaycastWaterPosition(screenPosition, out GlobalPosition waterDestination))
            {
                CommanderDepotService.SetStatus("Aim at water to launch the ship.");
                return false;
            }

            unitKey = string.Empty;
            CommanderStateService.RequestLaunchShip(key, waterDestination);
            return true;
        }

        if (!CommanderGameAccess.TryRaycastWorldPosition(screenPosition, out GlobalPosition destination))
        {
            CommanderDepotService.SetStatus("Aim at a ground point to place the reinforce target.");
            return false;
        }

        unitKey = string.Empty;
        CommanderStateService.RequestQuickReinforce(key, destination);
        return true;
    }
}
