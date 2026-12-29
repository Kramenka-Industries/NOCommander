using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The quick-reinforce sidebar (UI-3, U14): lists what is currently in the reserve, and picking one starts target
/// mode (<see cref="CommanderReinforceService"/>). Then one click in the world dispenses that unit at the nearest
/// friendly depot and drives it there - no hunting for a depot and moving the unit by hand. Shares the left sidebar
/// rectangle with the build menu because only one of them is open at a time.
/// </summary>
internal sealed class CommanderReinforceMenu
{
    private const float Pad = 8f;
    private const float RowHeight = 40f;

    private readonly CommanderReinforceService reinforceService;
    private bool open;
    private Vector2 scroll;

    internal CommanderReinforceMenu(CommanderReinforceService reinforceService)
    {
        this.reinforceService = reinforceService;
    }

    internal bool IsOpen => open;

    internal void Toggle()
    {
        if (open)
        {
            Close();
            return;
        }

        open = true;
        scroll = Vector2.zero;
    }

    internal void Close()
    {
        open = false;
        scroll = Vector2.zero;
    }

    internal void Draw()
    {
        if (!open)
        {
            return;
        }

        Rect panel = CommanderHudLayout.BuildMenu;
        CommanderUiTheme.Ensure();
        GUI.Box(panel, string.Empty, CommanderUiTheme.Panel);
        CommanderUiTheme.DrawFrame(panel, 1f);

        float x = panel.x + Pad;
        float width = panel.width - Pad * 2f;
        float y = panel.y + 6f;
        GUI.Label(new Rect(x, y, width - 34f, 22f), "QUICK REINFORCE", CommanderUiTheme.Header);
        if (GUI.Button(new Rect(panel.xMax - 34f, y - 2f, 26f, 22f), "X", CommanderUiTheme.DangerButton))
        {
            Close();
            return;
        }

        y += 24f;
        CommanderState? state = CommanderStateService.LocalState;
        if (state == null || state.Reserve.Count == 0)
        {
            GUI.Label(new Rect(x, y + 4f, width, 40f), "Reserve is empty. Produce a unit at a factory first.", CommanderUiTheme.MutedLabel);
            return;
        }

        const string hint = "Pick a unit, then right-click a ground point (or water for a ship) - it drives there under a FAST ATTACK order. Hold Shift to keep the unit picked for the next point. ESC cancels.";
        GUI.Label(new Rect(x, y, width, 30f), hint, CommanderUiTheme.MutedLabel);
        y += 32f;

        Rect view = new(x, y, width, Mathf.Max(40f, panel.yMax - y - Pad));
        Rect inner = new(0f, 0f, view.width - 18f, state.Reserve.Count * (RowHeight + 4f) + 4f);
        scroll = GUI.BeginScrollView(view, scroll, inner);
        for (int i = 0; i < state.Reserve.Count; i++)
        {
            CommanderReserveEntry entry = state.Reserve[i];
            if (entry.Count <= 0)
            {
                continue;
            }

            bool isVehicle = CommanderGameAccess.TryResolveVehicleDefinition(entry.Definition, out VehicleDefinition definition);
            ShipDefinition ship = null!;
            bool isShip = !isVehicle && CommanderGameAccess.TryResolveShipDefinition(entry.Definition, out ship);
            if (!isVehicle && !isShip)
            {
                continue;
            }

            string label = isShip
                ? CommanderGameAccess.GetUnitDefinitionLabel(ship)
                : CommanderGameAccess.GetVehicleLabel(definition);
            int queuedCount = 0;
            for (int q = 0; q < state.DispenseQueues.Count; q++)
            {
                CommanderDispenseQueueEntry queueEntry = state.DispenseQueues[q];
                if (string.Equals(queueEntry.Definition, entry.Definition, System.StringComparison.Ordinal))
                {
                    queuedCount += queueEntry.Count;
                }
            }

            string queueSuffix = queuedCount > 0 ? $"  (queued {queuedCount})" : string.Empty;
            Rect row = new(2f, i * (RowHeight + 4f), inner.width - 4f, RowHeight);
            if (GUI.Button(row, $"{label}  x{entry.Count}{queueSuffix}\n{(isShip ? "SELECT LAUNCH POINT" : "SEND TO TARGET")}", CommanderUiTheme.PrimaryButton))
            {
                reinforceService.BeginTargeting(entry.Definition);
                Close();
                break;
            }
        }

        GUI.EndScrollView();
    }

    /// <summary>The target cursor hint while a reserve unit is waiting for its destination point.</summary>
    internal void DrawTargetGhost()
    {
        if (!reinforceService.IsAwaitingTarget)
        {
            return;
        }

        bool isShip = CommanderGameAccess.TryResolveShipDefinition(reinforceService.UnitKey, out ShipDefinition ship);
        string label = isShip
            ? CommanderGameAccess.GetUnitDefinitionLabel(ship).ToUpperInvariant()
            : CommanderGameAccess.TryResolveVehicleDefinition(reinforceService.UnitKey, out VehicleDefinition definition)
                ? CommanderGameAccess.GetVehicleLabel(definition).ToUpperInvariant()
                : reinforceService.UnitKey.ToUpperInvariant();
        Vector2 guiPoint = CommanderUiScale.ScreenToGui(Input.mousePosition);
        bool onGround = isShip
            ? CommanderGameAccess.TryRaycastWaterPosition(Input.mousePosition, out _)
            : CommanderGameAccess.TryResolveOrderPoint(Input.mousePosition, out _);
        string text = onGround
            ? $"{(isShip ? "LAUNCH" : "REINFORCE")} {label}  |  RMB send  SHIFT keeps  ESC cancel"
            : (isShip ? "AIM AT WATER TO LAUNCH THE SHIP" : "AIM AT GROUND TO SEND THE REINFORCEMENT");
        Color color = onGround ? new Color(0.4f, 0.9f, 0.55f, 0.95f) : new Color(0.9f, 0.4f, 0.35f, 0.95f);

        CommanderUiTheme.Ensure();
        GUIStyle style = CommanderUiTheme.MutedLabel;
        float width = Mathf.Max(160f, style.CalcSize(new GUIContent(text)).x + 16f);
        Rect marker = new(guiPoint.x - width * 0.5f, guiPoint.y + 16f, width, 24f);
        Color previous = GUI.color;
        GUI.color = color;
        GUI.Box(marker, string.Empty, CommanderUiTheme.Panel);
        CommanderUiTheme.DrawFrame(marker, 1f);
        GUI.color = previous;
        GUI.Label(marker, text, CommanderUiTheme.MutedLabel);
    }
}
