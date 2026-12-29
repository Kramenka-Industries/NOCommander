using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The client half of quick reinforce (UI-3): pick a reserve unit, then right-click a world point. The point is an
/// order to the dispensed unit (D50, M12-A: the right button issues orders), so it is confirmed with the right
/// button, ESC cancels, and the left click that picked the card can never confirm. The order is a normal dispense at
/// the friendly depot nearest the target plus a FAST ATTACK order to the point, sent as one <c>QuickReinforce</c>
/// intent and finished on the server when the unit actually spawns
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
            ? $"Right-click a water rally point for the {label}. It enters at our sea spawn point on the map edge farthest from the enemy. ESC cancels."
            : $"Right-click a world point for the {label}. ESC cancels.");
    }

    internal void Cancel()
    {
        unitKey = string.Empty;
        clickArmed = false;
    }

    /// <summary>
    /// The confirm needs a fresh right press that happened *after* target mode began, so a right button already
    /// held when the card was picked (or the left click that picked it) can never place the target.
    /// </summary>
    internal void Tick()
    {
        if (!IsAwaitingTarget)
        {
            clickArmed = false;
            return;
        }

        if (CommanderSettings.SecondaryAction.IsDown())
        {
            clickArmed = true;
        }
    }

    internal bool ClickArmed => clickArmed;

    /// <summary>Right click while awaiting a target: send the dispense + FAST ATTACK order at the raycast ground point.</summary>
    internal bool TryConfirmFromScreen(Vector2 screenPosition)
    {
        if (!IsAwaitingTarget || !clickArmed)
        {
            return false;
        }

        clickArmed = false;
        string key = unitKey;

        // A click on a map projects its world point and carries no ground/water split (M12-B), so on the map both a
        // ship's rally point and a ground target use it; in the world a ship still needs water under the cursor.
        CommanderTacticalMapService? map = CommanderTacticalMapService.Instance;
        GlobalPosition mapPoint = default;
        bool onMap = map != null && map.TryGetMapCursorPoint(screenPosition, out mapPoint);
        if (CommanderGameAccess.TryResolveShipDefinition(key, out _))
        {
            if (!onMap && !CommanderGameAccess.TryRaycastWaterPosition(screenPosition, out mapPoint))
            {
                CommanderDepotService.SetStatus("Aim at water to launch the ship.");
                return false;
            }

            unitKey = string.Empty;
            CommanderStateService.RequestLaunchShip(key, mapPoint);
            return true;
        }

        if (!onMap && !CommanderGameAccess.TryRaycastWorldPosition(screenPosition, out mapPoint))
        {
            CommanderDepotService.SetStatus("Aim at a ground point to place the reinforce target.");
            return false;
        }

        unitKey = string.Empty;
        CommanderStateService.RequestQuickReinforce(key, mapPoint);
        return true;
    }
}
