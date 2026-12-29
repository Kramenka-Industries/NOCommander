using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// TEMPORARY M1-M5 harness, deleted once the real Commander UI exists. F6-F11 are used without modifiers, with
/// Shift for the second action on each (F12 is avoided: Steam grabs it for screenshots).
/// F6 cycle factory type, F7 cycle product, F8 build the factory where the cursor is, F9 claim/release the role,
/// F10 +1000 cash, F11 +1 reserve; Shift+F9 disband the selected unit, Shift+F10 dispense one reserve unit,
/// Shift+F11 -1 reserve, Shift+F7 task or release the nearest friendly factory.
/// The corner label shows the synced state, the caps, the reserve, the factories, the economy rate and the newest
/// cash-flow lines so a host and a client can be compared by eye. Every key goes through the same intent path a
/// real order will use (D2).
/// </summary>
internal sealed class CommanderDebugPatch : MonoBehaviour
{
    private const float CashStep = 1000f;
    private const float PanelWidth = 1040f;
    private const float PanelHeight = 108f;
    private const float LineHeight = 18f;
    private const float PanelPadding = 8f;
    private const float Gap = 12f;
    private const float FactoryPickRadiusMeters = 400f;
    private const int ShownTransactions = 2;

    private readonly StringBuilder lineBuilder = new();
    private readonly List<VehicleDefinition> products = new();
    private int factoryIndex;
    private int productIndex;

    private void Update()
    {
        if (!CommanderStateService.Active || CommanderPlugin.Instance?.IsCommanderModeActive != true)
        {
            return;
        }

        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

        if (Input.GetKeyDown(KeyCode.F6))
        {
            CycleFactoryType();
        }

        if (Input.GetKeyDown(KeyCode.F7))
        {
            if (shift)
            {
                TaskOrReleaseNearestFactory();
            }
            else
            {
                CycleProduct();
            }
        }

        if (Input.GetKeyDown(KeyCode.F8))
        {
            BuildFactoryAtCrosshair();
        }

        if (Input.GetKeyDown(KeyCode.F9))
        {
            if (shift)
            {
                Unit? selected = CommanderSelectionService.Instance?.FocusedSelection;
                if (selected != null)
                {
                    CommanderStateService.RequestDisband(selected.persistentID.Id);
                }
            }
            else
            {
                CommanderStateService.RequestClaimOrRelease();
            }
        }

        if (Input.GetKeyDown(KeyCode.F10))
        {
            if (shift)
            {
                FactionHQ? hq = CommanderGameAccess.GetLocalHq();
                VehicleDepot? depot = hq != null ? CommanderDepotService.FindAnyFriendlyDepot(hq) : null;
                Unit? depotOwner = depot != null ? CommanderGameAccess.GetDepotOwner(depot) : null;
                CommanderStateService.RequestDispense(
                    CommanderSettings.DebugReserveUnit,
                    depotOwner != null ? depotOwner.persistentID.Id : 0u);
            }
            else
            {
                CommanderStateService.RequestDebugAddCash(CashStep);
            }
        }

        if (Input.GetKeyDown(KeyCode.F11))
        {
            if (shift)
            {
                CommanderStateService.RequestDebugTakeReserve();
            }
            else
            {
                CommanderStateService.RequestDebugAddReserve();
            }
        }
    }

    private void CycleFactoryType()
    {
        List<string> keys = CommanderFactoryCatalog.GetAvailableFactoryKeys();
        if (keys.Count == 0)
        {
            CommanderProductionService.SetStatus("No factory building found in this installation.");
            return;
        }

        factoryIndex = (factoryIndex + 1) % keys.Count;
        CommanderProductionService.SetStatus($"Factory type: {CommanderFactoryCatalog.GetBuildingLabel(keys[factoryIndex])}.");
    }

    private void CycleProduct()
    {
        products.Clear();
        products.AddRange(CommanderFactoryCatalog.GetProducts());
        if (products.Count == 0)
        {
            CommanderProductionService.SetStatus("No vehicle definition available to produce.");
            return;
        }

        productIndex = (productIndex + 1) % products.Count;
        CommanderProductionService.SetStatus($"Product: {CommanderFactoryCatalog.GetProductLabel(products[productIndex])}.");
    }

    private void BuildFactoryAtCrosshair()
    {
        List<string> keys = CommanderFactoryCatalog.GetAvailableFactoryKeys();
        if (keys.Count == 0)
        {
            CommanderProductionService.SetStatus("No factory building found in this installation.");
            return;
        }

        products.Clear();
        products.AddRange(CommanderFactoryCatalog.GetProducts());
        if (products.Count == 0)
        {
            CommanderProductionService.SetStatus("No vehicle definition available to produce.");
            return;
        }

        string buildingKey = keys[factoryIndex % keys.Count];
        VehicleDefinition product = products[productIndex % products.Count];
        Vector2 cursor = Input.mousePosition;
        if (!CommanderConstructionService.TryFindPlacementPoint(cursor, out GlobalPosition position, out string error))
        {
            CommanderProductionService.SetStatus(error);
            return;
        }

        Camera? viewCamera = SceneSingleton<CameraStateManager>.i?.mainCamera;
        float yaw = viewCamera != null ? viewCamera.transform.eulerAngles.y : 0f;
        CommanderStateService.RequestBuildFactory(
            buildingKey,
            CommanderGameAccess.GetDefinitionKey(product),
            position,
            yaw);
    }

    /// <summary>Tasks the closest friendly factory, or releases it when it is already a tasked one.</summary>
    private void TaskOrReleaseNearestFactory()
    {
        FactionHQ? hq = CommanderGameAccess.GetLocalHq();
        if (hq == null)
        {
            return;
        }

        if (!CommanderGameAccess.TryRaycastWorldPosition(Input.mousePosition, out GlobalPosition aim))
        {
            CommanderProductionService.SetStatus("Aim at the ground near a factory.");
            return;
        }

        Unit? nearest = null;
        float best = FactoryPickRadiusMeters;
        Factory[] factories = Object.FindObjectsByType<Factory>(FindObjectsSortMode.None);
        for (int i = 0; i < factories.Length; i++)
        {
            Factory factory = factories[i];
            if (factory == null || factory.attachedUnit == null || factory.attachedUnit.disabled)
            {
                continue;
            }

            if (!CommanderGameAccess.IsFriendlyUnit(factory.attachedUnit, hq))
            {
                continue;
            }

            float distance = CommanderGameAccess.HorizontalDistance(factory.attachedUnit.transform.position, aim.ToLocalPosition());
            if (distance < best)
            {
                best = distance;
                nearest = factory.attachedUnit;
            }
        }

        if (nearest == null)
        {
            CommanderProductionService.SetStatus("No friendly factory near the cursor.");
            return;
        }

        if (CommanderProductionService.IsTasked(nearest.persistentID.Id))
        {
            CommanderStateService.RequestReleaseFactory(nearest.persistentID.Id);
        }
        else
        {
            CommanderStateService.RequestTaskFactory(nearest.persistentID.Id);
        }
    }

    private void OnGUI()
    {
        // Commanders only: the harness is part of Commander mode, not a mission HUD.
        if (!CommanderStateService.Active
            || CommanderPlugin.Instance?.IsCommanderModeActive != true
            || CommanderOverlayUi.Instance?.CommanderUiHidden == true)
        {
            return;
        }

        // Drawn through the HUD's own scale matrix and theme, docked bottom-left above the selection card, so it
        // matches the rest of the Commander HUD instead of floating over the base game's chat and kill feed.
        Matrix4x4 previousMatrix = CommanderUiScale.Begin();
        try
        {
            DrawPanel();
        }
        finally
        {
            CommanderUiScale.End(previousMatrix);
        }
    }

    private void DrawPanel()
    {
        CommanderUiTheme.Ensure();

        CommanderState? state = CommanderStateService.LocalState;
        FactionHQ? hq = CommanderGameAccess.GetLocalHq();
        string role = CommanderStateService.IsServer ? "server" : "client";

        string header = state == null
            ? $"DEBUG  [{role}]  no faction state"
            : $"DEBUG  [{role}]  {CommanderStateService.FactionName(hq)}   owner {CommanderStateService.OwnerLabel(state)}"
                + $"   cash {state.Cash:0.#}   score {state.CommanderScore:0.#}   rev {state.Revision}";
        string caps = state == null ? string.Empty : CommanderCapService.Describe(state) + BuildReserveList(state);
        string factories = BuildFactoryList(state);

        string economy = state == null
            ? string.Empty
            : $"income {CommanderEconomyService.ComputeIncome(hq):0.##} every {CommanderSettings.IncomeIntervalSeconds:0}s"
                + $"   next in {CommanderEconomyService.SecondsUntilNextIncome(hq):0}s";
        string feed = BuildFeed(state);

        string footer = $"F6 factory  F7 product  +F7 task/release  F8 build  F9 claim  +F9 disband"
            + $"  F10 +{CashStep:0}  +F10 dispense  F11 +reserve  +F11 -reserve   peers {CommanderHandshake.Peers.Count}";

        string status = CommanderStateService.StatusText;
        if (!string.IsNullOrEmpty(CommanderDepotService.StatusText))
        {
            status = string.IsNullOrEmpty(status) ? CommanderDepotService.StatusText : status + " | " + CommanderDepotService.StatusText;
        }

        if (!string.IsNullOrEmpty(CommanderProductionService.StatusText))
        {
            status = string.IsNullOrEmpty(status) ? CommanderProductionService.StatusText : status + " | " + CommanderProductionService.StatusText;
        }

        if (!string.IsNullOrEmpty(CommanderBuildOrderService.StatusText))
        {
            status = string.IsNullOrEmpty(status) ? CommanderBuildOrderService.StatusText : status + " | " + CommanderBuildOrderService.StatusText;
        }

        if (!string.IsNullOrEmpty(CommanderRepairOrderService.StatusText))
        {
            status = string.IsNullOrEmpty(status) ? CommanderRepairOrderService.StatusText : status + " | " + CommanderRepairOrderService.StatusText;
        }

        if (!string.IsNullOrEmpty(CommanderWreckService.StatusText))
        {
            status = string.IsNullOrEmpty(status) ? CommanderWreckService.StatusText : status + " | " + CommanderWreckService.StatusText;
        }

        // Bottom-left, clear of the selection card that owns the bottom-left corner.
        Rect selection = CommanderHudLayout.SelectionCard;
        float width = Mathf.Min(PanelWidth, Mathf.Max(240f, CommanderUiScale.Width - Gap * 2f));
        Rect rect = new(selection.x, selection.y - PanelHeight - Gap, width, PanelHeight);

        GUI.Box(rect, string.Empty, CommanderUiTheme.Panel);
        CommanderUiTheme.DrawFrame(rect, 1f);

        float x = rect.x + PanelPadding;
        float textWidth = rect.width - PanelPadding * 2f;
        float y = rect.y + 4f;
        GUI.Label(new Rect(x, y, textWidth, LineHeight), header, CommanderUiTheme.Header);
        y += LineHeight;
        GUI.Label(new Rect(x, y, textWidth, LineHeight), caps, CommanderUiTheme.MutedLabel);
        y += LineHeight;
        GUI.Label(new Rect(x, y, textWidth, LineHeight), factories, CommanderUiTheme.MutedLabel);
        y += LineHeight;
        GUI.Label(new Rect(x, y, textWidth, LineHeight), economy + feed, CommanderUiTheme.MutedLabel);
        y += LineHeight;
        GUI.Label(new Rect(x, y, textWidth, LineHeight), $"{footer}   |   {status}", CommanderUiTheme.MutedLabel);
    }

    private string BuildFactoryList(CommanderState? state)
    {
        if (state == null || state.Factories.Count == 0)
        {
            return "factories: none";
        }

        lineBuilder.Clear();
        lineBuilder.Append("factories:");
        int count = Mathf.Min(4, state.Factories.Count);
        for (int i = 0; i < count; i++)
        {
            CommanderFactoryEntry entry = state.Factories[i];
            lineBuilder.Append(' ').Append(entry.ProductKey);
            if (entry.IsTasked)
            {
                lineBuilder.Append("(tasked)");
            }

            if (entry.IsPaused)
            {
                lineBuilder.Append("(paused)");
            }

            lineBuilder.Append(';');
        }

        if (state.Factories.Count > count)
        {
            lineBuilder.Append(" +").Append(state.Factories.Count - count);
        }

        return lineBuilder.ToString();
    }

    private string BuildReserveList(CommanderState? state)
    {
        if (state == null || state.Reserve.Count == 0)
        {
            return "  |  reserve: empty";
        }

        lineBuilder.Clear();
        lineBuilder.Append("  |  reserve:");
        int count = Mathf.Min(4, state.Reserve.Count);
        for (int i = 0; i < count; i++)
        {
            CommanderReserveEntry entry = state.Reserve[i];
            lineBuilder.Append(' ').Append(entry.Definition).Append('x').Append(entry.Count);
        }

        return lineBuilder.ToString();
    }

    private string BuildFeed(CommanderState? state)
    {
        if (state == null || state.Transactions.Count == 0)
        {
            return "  |  feed: -";
        }

        lineBuilder.Clear();
        lineBuilder.Append("  |  feed:");
        int count = Mathf.Min(ShownTransactions, state.Transactions.Count);
        for (int i = 0; i < count; i++)
        {
            CommanderTransactionEntry entry = state.Transactions[i];
            lineBuilder.Append(' ').Append(entry.Amount >= 0f ? '+' : '-').Append(Mathf.Abs(entry.Amount).ToString("0.#"))
                .Append(' ').Append(entry.Text).Append(';');
        }

        return lineBuilder.ToString();
    }
}
