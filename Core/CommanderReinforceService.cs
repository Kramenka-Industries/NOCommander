using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The client half of quick reinforce (UI-3): pick a reserve unit, then right-click a world point. The point is an
/// order to the dispensed unit (D50, M12-A: the right button issues orders), so it is confirmed with the right
/// button, ESC cancels, and the left click that picked the card can never confirm. The order is a normal dispense at
/// the friendly depot nearest the target plus a FAST ATTACK order to the point, sent as one <c>QuickReinforce</c>
/// intent and finished on the server when the unit actually spawns
/// (<see cref="CommanderDepotService.TryQuickReinforce"/>). Client-side targeting state only.
///
/// <para>Rapid placement (M14, D52, O45): holding Shift (the same queue modifier the console orders use, D40) while
/// confirming keeps the picked unit armed, so the next right click places another one on a new point - the whole
/// point of picking a unit once. Without Shift the mode ends after the one placement, as before. A kept pick still
/// needs a fresh right press per placement, ends with ESC, and ends by itself when the reserve runs out of that
/// unit (the server refuses and the status line says so).</para>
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
            ? $"Right-click a water rally point for the {label}. It enters at our sea spawn point on the map edge farthest from the enemy. Shift+right click keeps it picked for more. ESC cancels."
            : $"Right-click a world point for the {label}. Shift+right click keeps it picked for more. ESC cancels.");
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

        // A kept Shift pick ends by itself once the reserve has no more of that unit (M14, D52): the last placement
        // (or a queued dispense) consumed the stock, so the mode must not sit armed on a unit that cannot come.
        if (!HasReserveLeft(unitKey))
        {
            Cancel();
            CommanderDepotService.SetStatus("The reserve has no more of that unit; pick another in the reinforce panel.");
            return;
        }

        if (CommanderShortcutInput.IsDown(CommanderSettings.SecondaryAction))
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
        bool keepPick = CommanderShortcutInput.IsPressed(CommanderSettings.AddToSelection) && HasReserveLeft(key);

        if (CommanderGameAccess.TryResolveShipDefinition(key, out _))
        {
            if (!onMap && !CommanderGameAccess.TryRaycastWaterPosition(screenPosition, out mapPoint))
            {
                CommanderDepotService.SetStatus("Aim at water to launch the ship.");
                return false;
            }

            if (!keepPick)
            {
                unitKey = string.Empty;
            }

            CommanderStateService.RequestLaunchShip(key, mapPoint);
            return true;
        }

        if (!onMap && !CommanderGameAccess.TryRaycastWorldPosition(screenPosition, out mapPoint))
        {
            CommanderDepotService.SetStatus("Aim at a ground point to place the reinforce target.");
            return false;
        }

        if (!keepPick)
        {
            unitKey = string.Empty;
        }

        CommanderStateService.RequestQuickReinforce(key, mapPoint);
        return true;
    }

    /// <summary>
    /// True when the reserve still holds one of the picked unit beyond what is already queued to come out (M14,
    /// D52): a kept Shift pick stays armed only while another reinforcement can actually be sent, so the mode never
    /// sits armed on a unit the reserve no longer has. The server still has the last word (U17).
    /// </summary>
    private static bool HasReserveLeft(string key)
    {
        CommanderState? state = CommanderStateService.LocalState;
        if (state == null || string.IsNullOrEmpty(key))
        {
            return false;
        }

        int available = CommanderReserveService.CountOf(state, key);
        for (int i = 0; i < state.DispenseQueues.Count; i++)
        {
            if (string.Equals(state.DispenseQueues[i].Definition, key, System.StringComparison.Ordinal))
            {
                available -= state.DispenseQueues[i].Count;
            }
        }

        return available > 0;
    }
}
