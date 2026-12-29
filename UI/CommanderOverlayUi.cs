using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using NuclearOption.MissionEditorScripts;
using UnityEngine;

namespace NuclearOptionCommander;

internal sealed class CommanderOverlayUi
{
    internal static CommanderOverlayUi? Instance { get; private set; }

    private const int SettingsWindowId = 0x434F4D53;

    private readonly CommanderSelectionService selectionService;
    private readonly CommanderMoveService moveService;
    private readonly CommanderSpawnService spawnService;
    private readonly CommanderRadarService radarService;
    private readonly CommanderMobileEmplacementService mobileEmplacementService;
    private readonly CommanderRepairService repairService;
    private readonly CommanderNavalPurchaseService navalPurchaseService;
    private readonly CommanderNavalPurchaseUi navalPurchaseUi;
    private readonly CommanderWorldMarkerRenderer worldMarkerRenderer;
    private readonly Action exitCommander;

    private bool settingsVisible;
    private bool settingsHelpVisible;
    private int settingsTab;
    private string? bindingCapture;
    private readonly Dictionary<Canvas, bool> screenshotCanvasStates = new();
    private int screenshotUiStage;
    private bool reopenTacticalMapAfterScreenshot;
    private bool showNavalUi = CommanderSettings.ShowNavalUi;
    private bool showTacticalMap = CommanderSettings.ShowTacticalMap;
    private bool showWorldMarkers = CommanderSettings.ShowWorldMarkers;
    private bool edgeScrollEnabled = CommanderSettings.EdgeScrollEnabled;
    private bool positionsInitialized;
    private Rect launcherRect;
    private Rect settingsWindowRect;

    private readonly CommanderTopBar topBar = new();
    private readonly CommanderSelectionCard selectionCard;
    private readonly CommanderCommandCard commandCard;
    private readonly CommanderGroupCard groupCard;
    private readonly CommanderBuildService buildService;
    private readonly CommanderBuildMenu buildMenu;
    private readonly CommanderReinforceService reinforceService;
    private readonly CommanderReinforceMenu reinforceMenu;
    private readonly CommanderOrderTargetService orderTargetService;
    private readonly CommanderUnitPanel unitPanel = new();

    internal CommanderOverlayUi(
        CommanderSelectionService selectionService,
        CommanderMoveService moveService,
        CommanderSpawnService spawnService,
        CommanderRadarService radarService,
        CommanderMobileEmplacementService mobileEmplacementService,
        CommanderRepairService repairService,
        CommanderNavalPurchaseService navalPurchaseService,
        Action exitCommander)
    {
        Instance = this;
        this.selectionService = selectionService;
        this.moveService = moveService;
        this.spawnService = spawnService;
        this.radarService = radarService;
        this.mobileEmplacementService = mobileEmplacementService;
        this.repairService = repairService;
        this.navalPurchaseService = navalPurchaseService;
        this.exitCommander = exitCommander;
        navalPurchaseUi = new CommanderNavalPurchaseUi(navalPurchaseService);
        worldMarkerRenderer = new CommanderWorldMarkerRenderer(
            selectionService,
            moveService,
            spawnService);
        selectionCard = new CommanderSelectionCard(selectionService);
        groupCard = new CommanderGroupCard(selectionService);
        buildService = new CommanderBuildService();
        buildMenu = new CommanderBuildMenu(buildService);
        reinforceService = new CommanderReinforceService();
        reinforceMenu = new CommanderReinforceMenu(reinforceService);
        orderTargetService = new CommanderOrderTargetService(selectionService);
        commandCard = new CommanderCommandCard(
            selectionService,
            moveService,
            radarService,
            repairService,
            mobileEmplacementService,
            spawnService,
            buildMenu,
            buildService,
            orderTargetService);
    }

    internal void Activate()
    {
        navalPurchaseUi.Hide();
        buildMenu.Close();
        buildService.Cancel();
        reinforceMenu.Close();
        reinforceService.Cancel();
        orderTargetService.Cancel();
        CommanderFlareService.CancelPlacement();
        unitPanel.Close();
        ResetScreenshotUi();
        settingsVisible = false;
        bindingCapture = null;
    }

    internal void Deactivate()
    {
        buildMenu.Close();
        buildService.Cancel();
        reinforceMenu.Close();
        reinforceService.Cancel();
        orderTargetService.Cancel();
        CommanderFlareService.CancelPlacement();
        unitPanel.Close();
        ResetScreenshotUi();
        settingsVisible = false;
        bindingCapture = null;
        navalPurchaseUi.Hide();
    }

    internal void Tick()
    {
        CommanderUiTheme.Ensure();
        if (screenshotUiStage == 2)
        {
            MaintainAllUiHidden();
        }
        if (!showTacticalMap && CommanderTacticalMapService.Instance?.IsOpen == true)
        {
            CommanderTacticalMapService.Instance.Close();
        }

        float settingsWidth = Mathf.Min(680f, CommanderUiScale.Width - 24f);
        float settingsHeight = Mathf.Min(660f, CommanderUiScale.Height - 24f);
        if (!positionsInitialized)
        {
            settingsWindowRect = new Rect(
                Mathf.Max(12f, (CommanderUiScale.Width - settingsWidth) * 0.5f),
                Mathf.Max(12f, (CommanderUiScale.Height - settingsHeight) * 0.5f),
                settingsWidth,
                settingsHeight);
            positionsInitialized = true;
        }
        else
        {
            settingsWindowRect.width = settingsWidth;
            settingsWindowRect.height = settingsHeight;
        }

        settingsWindowRect = CommanderUiTheme.ClampWindow(settingsWindowRect);
        TickBuildKey();
        buildService.Tick();
        commandCard.Tick();
        unitPanel.Tick();
    }

    /// <summary>
    /// The build key (M12-D, O38): a real global binding, so the build sidebar opens (and closes) with no unit
    /// selected at all - the card cell that used to own `B` is only shown for a selected builder. It closes the
    /// reinforce sidebar when it opens the build one, exactly like the cell does.
    /// </summary>
    private void TickBuildKey()
    {
        if (!CommanderShortcutInput.IsDown(CommanderSettings.BuildMenu)
            || settingsVisible
            || bindingCapture != null
            || InputFieldChecker.InsideInputField)
        {
            return;
        }

        if (!buildMenu.IsOpen)
        {
            reinforceMenu.Close();
        }

        buildMenu.Toggle();
    }

    /// <summary>
    /// The `I` key (M11-D, schema): open or close the unit information panel. ESC also closes it, and the panel
    /// never traps the mouse (it is read-only), so no other input mode is affected.
    /// </summary>
    internal void TickUnitPanel(CommanderSelectionService? selectionService)
    {
        if (CommanderShortcutInput.IsDown(CommanderSettings.UnitPanel))
        {
            unitPanel.Toggle(selectionService);
            return;
        }

        if (unitPanel.Visible && CommanderGameInput.CancelDown)
        {
            unitPanel.Close();
        }
    }

    internal bool ContainsScreenPoint(Vector2 screenPoint)
    {
        if (screenshotUiHidden)
        {
            return false;
        }

        if (settingsVisible && settingsWindowRect.Contains(CommanderUiScale.ScreenToGui(screenPoint)))
        {
            return true;
        }

        if (showNavalUi && navalPurchaseUi.ContainsScreenPoint(screenPoint))
        {
            return true;
        }

        if (!CommanderFeatureGate.AdvancedFeaturesEnabled)
        {
            return false;
        }

        bool hasSelection = selectionService.SelectedUnits.Count > 0 || selectionService.HasPendingOrder;
        return CommanderHudLayout.ContainsScreenPoint(
            screenPoint,
            hasSelection,
            groupCard.HasAnyActiveGroup,
            buildMenu.IsOpen || reinforceMenu.IsOpen);
    }

    /// <summary>
    /// The CMD launcher shown outside Commander mode: pressing it claims the Commander seat and drops the camera
    /// into the RTS view (U11). It is greyed out when another player already holds the faction's seat (D3).
    /// </summary>
    internal void DrawInactiveLauncher(Action activateCommander)
    {
        CommanderUiTheme.Ensure();
        float centerY = CommanderUiScale.Height * 0.5f;
        launcherRect = new Rect(10f, centerY - 42f, 52f, 84f);

        bool advanced = CommanderFeatureGate.AdvancedFeaturesEnabled;
        bool seatTaken = advanced && CommanderStateService.IsSeatHeldByOther;
        bool oldEnabled = GUI.enabled;
        GUI.enabled = oldEnabled && !seatTaken;

        EventType activationEvent = Event.current.type;
        if (GUI.Button(launcherRect, seatTaken ? "CMD\nTAKEN" : "CMD", CommanderUiTheme.PrimaryButton)
            && activationEvent == EventType.MouseUp
            && !seatTaken)
        {
            GUI.FocusControl(null);
            activateCommander();
        }

        GUI.enabled = oldEnabled;

        if (seatTaken && launcherRect.Contains(Event.current.mousePosition))
        {
            CommanderState? state = CommanderStateService.LocalState;
            string owner = CommanderStateService.OwnerLabel(state);
            Rect tip = new(launcherRect.xMax + 6f, launcherRect.y + 8f, 260f, 24f);
            GUI.Box(tip, string.Empty, CommanderUiTheme.Panel);
            GUI.Label(new Rect(tip.x + 6f, tip.y + 3f, tip.width - 12f, 18f), $"{owner} commands this faction.", CommanderUiTheme.MutedLabel);
        }
    }

    internal void Draw()
    {
        if (screenshotUiHidden)
        {
            return;
        }

        CommanderUiTheme.Ensure();
        if (showWorldMarkers)
        {
            worldMarkerRenderer.Draw();
        }

        CommanderFlareService.DrawWorld();

        if (!CommanderFeatureGate.AdvancedFeaturesEnabled)
        {
            DrawInactiveLauncherHint();
            DrawSettingsWindowIfVisible();
            return;
        }

        topBar.Draw(ToggleSettings, exitCommander, ToggleReinforce);
        selectionCard.Draw();

        // The command card exists only while something is selected (a unit, a building or a planned build order);
        // the group strip only while a group holds units, and it drops to the bottom edge when the card is hidden.
        bool hasSelection = selectionService.SelectedUnits.Count > 0 || selectionService.HasPendingOrder;
        if (hasSelection)
        {
            commandCard.Draw();
        }

        if (groupCard.HasAnyActiveGroup)
        {
            groupCard.Draw(hasSelection);
        }

        buildMenu.Draw();
        buildMenu.DrawPlacementGhost();
        buildMenu.DrawPendingOrders();
        reinforceMenu.Draw();
        reinforceMenu.DrawTargetGhost();
        orderTargetService.DrawGhost();
        CommanderLineOfFireService.Draw();
        float unitPanelInset = buildMenu.IsOpen ? CommanderHudLayout.BuildMenuWidth + CommanderHudLayout.Margin : 0f;
        unitPanel.Draw(unitPanelInset);
        if (showNavalUi && navalPurchaseUi.Visible)
        {
            navalPurchaseUi.Draw();
        }

        DrawSettingsWindowIfVisible();
    }

    private void DrawInactiveLauncherHint()
    {
        Rect bar = CommanderHudLayout.TopBar;
        GUI.Box(bar, string.Empty, CommanderUiTheme.Panel);
        string mission = string.IsNullOrWhiteSpace(CommanderFeatureGate.MissionName)
            ? "UNKNOWN MISSION"
            : CommanderFeatureGate.MissionName.ToUpperInvariant();
        GUI.Label(new Rect(10f, bar.y + 6f, 460f, 22f), $"CORE MODE  |  {mission}", CommanderUiTheme.MutedLabel);
        if (GUI.Button(new Rect(bar.xMax - 86f, bar.y + 5f, 78f, 24f), "SETTINGS", CommanderUiTheme.Button))
        {
            ToggleSettings();
        }
    }

    private void ToggleSettings()
    {
        settingsVisible = !settingsVisible;
        bindingCapture = null;
    }

    private void ToggleReinforce()
    {
        if (!reinforceMenu.IsOpen)
        {
            buildMenu.Close();
            buildService.Cancel();
        }

        reinforceMenu.Toggle();
    }

    /// <summary>Closes the quick-reinforce panel and cancels target mode; the build menu opens in the same slot.</summary>
    internal void CloseReinforceMenu()
    {
        reinforceMenu.Close();
        reinforceService.Cancel();
    }

    private bool screenshotUiHidden => screenshotUiStage != 0;
    internal bool CommanderUiHidden => screenshotUiHidden;
    internal bool ShowTacticalMapUi => CommanderFeatureGate.AdvancedFeaturesEnabled
        && showTacticalMap
        && !screenshotUiHidden;
    internal void ToggleScreenshotUi()
    {
        if (screenshotUiStage == 0)
        {
            screenshotUiStage = 1;
            reopenTacticalMapAfterScreenshot = CommanderTacticalMapService.Instance?.IsOpen == true;
            if (reopenTacticalMapAfterScreenshot)
            {
                CommanderTacticalMapService.Instance?.Close();
            }
            return;
        }

        if (screenshotUiStage == 1)
        {
            screenshotUiStage = 2;
            MaintainAllUiHidden();
            return;
        }

        RestoreBaseUi();
        screenshotUiStage = 0;
        if (reopenTacticalMapAfterScreenshot && showTacticalMap)
        {
            CommanderTacticalMapService.Instance?.Open();
        }
        reopenTacticalMapAfterScreenshot = false;
    }

    private void MaintainAllUiHidden()
    {
        Canvas[] canvases = UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None);
        for (int i = 0; i < canvases.Length; i++)
        {
            Canvas canvas = canvases[i];
            if (!screenshotCanvasStates.ContainsKey(canvas))
            {
                screenshotCanvasStates.Add(canvas, canvas.enabled);
            }
            canvas.enabled = false;
        }
    }

    private void RestoreBaseUi()
    {
        foreach (KeyValuePair<Canvas, bool> entry in screenshotCanvasStates)
        {
            if (entry.Key != null)
            {
                entry.Key.enabled = entry.Value;
            }
        }
        screenshotCanvasStates.Clear();
    }

    private void ResetScreenshotUi()
    {
        RestoreBaseUi();
        screenshotUiStage = 0;
        reopenTacticalMapAfterScreenshot = false;
    }
    private void DrawSettingsWindowIfVisible()
    {
        if (settingsVisible)
        {
            settingsWindowRect = GUI.Window(
                SettingsWindowId,
                settingsWindowRect,
                DrawSettingsWindow,
                "COMMANDER SETTINGS",
                CommanderUiTheme.Window);
        }
    }

    private void DrawSettingsWindow(int windowId)
    {
        CaptureBindingInput();
        if (CommanderUiTheme.DrawHelpButton(settingsWindowRect.width, ref settingsHelpVisible))
        {
            CommanderUiTheme.DrawHelpOverlay(
                new Rect(12f, 34f, settingsWindowRect.width - 24f, 74f),
                "Settings are saved in the BepInEx configuration. Commander camera bindings are read only while Commander mode is active and do not alter aircraft controls.");
        }
        if (GUI.Button(new Rect(settingsWindowRect.width - 34f, 3f, 26f, 22f), "X", CommanderUiTheme.Button))
        {
            settingsVisible = false;
            bindingCapture = null;
        }

        float y = settingsHelpVisible ? 118f : 38f;
        float tabWidth = (settingsWindowRect.width - 36f) / 2f;
        DrawSettingsTab(new Rect(12f, y, tabWidth, 32f), "UI / HIDE", 0);
        DrawSettingsTab(new Rect(12f + tabWidth, y, tabWidth, 32f), "CONTROLS", 1);
        y += 44f;

        if (settingsTab == 0)
        {
            DrawUiSettings(y);
        }
        else
        {
            DrawControlSettings(y);
        }

        GUI.DragWindow(new Rect(0f, 0f, settingsWindowRect.width - 72f, 28f));
    }

    private void DrawSettingsTab(Rect rect, string label, int tab)
    {
        if (GUI.Button(rect, label, settingsTab == tab ? CommanderUiTheme.SelectedButton : CommanderUiTheme.Button))
        {
            settingsTab = tab;
            bindingCapture = null;
        }
    }

    private void DrawUiSettings(float y)
    {
        GUI.Box(new Rect(12f, y, settingsWindowRect.width - 24f, 164f), string.Empty, CommanderUiTheme.Panel);
        float left = 28f;
        float right = settingsWindowRect.width * 0.5f + 10f;
        float width = settingsWindowRect.width * 0.5f - 40f;
        showTacticalMap = GUI.Toggle(new Rect(left, y + 16f, width, 28f), showTacticalMap, "Tactical map", CommanderUiTheme.Toggle);
        showWorldMarkers = GUI.Toggle(new Rect(right, y + 16f, width, 28f), showWorldMarkers, "World markers", CommanderUiTheme.Toggle);
        showNavalUi = GUI.Toggle(new Rect(left, y + 50f, width, 28f), showNavalUi, "Naval panel", CommanderUiTheme.Toggle);
        edgeScrollEnabled = GUI.Toggle(new Rect(right, y + 50f, width, 28f), edgeScrollEnabled, "Edge scroll", CommanderUiTheme.Toggle);

        SaveUiVisibilitySettings();
        GUI.Label(
            new Rect(28f, y + 84f, settingsWindowRect.width - 56f, 20f),
            $"UI scale for {Screen.width} x {Screen.height}: {CommanderSettings.UiScale:0.##} preset x {CommanderSettings.HudScale:0.##} config (UI/HudScale)",
            CommanderUiTheme.MutedLabel);
        GUI.Label(
            new Rect(28f, y + 108f, settingsWindowRect.width - 56f, 20f),
            $"{CommanderSettings.ToggleUi} cycles visible, Commander UI hidden, and all UI hidden.",
            CommanderUiTheme.MutedLabel);
        GUI.Label(
            new Rect(28f, y + 132f, settingsWindowRect.width - 56f, 20f),
            "The Commander HUD is a fixed edge layout (top bar, minimap, selection card, command card).",
            CommanderUiTheme.MutedLabel);
    }

    private void SaveUiVisibilitySettings()
    {
        CommanderSettings.ShowTacticalMap = showTacticalMap;
        CommanderSettings.ShowNavalUi = showNavalUi;
        CommanderSettings.ShowWorldMarkers = showWorldMarkers;
        CommanderSettings.EdgeScrollEnabled = edgeScrollEnabled;
    }

    private void DrawControlSettings(float y)
    {
        GUI.Box(new Rect(12f, y, settingsWindowRect.width - 24f, 520f), string.Empty, CommanderUiTheme.Panel);
        GUI.Label(
            new Rect(24f, y + 8f, settingsWindowRect.width - 48f, 32f),
            "Bindings are active only in Commander mode. Mouse: left selects and works the menus, right orders units, the middle button is camera only (drag rotates, double click = birds-eye) and the wheel zooms, or tilts with the tilt modifier. Escape cancels.",
            CommanderUiTheme.MutedLabel);

        float columnWidth = (settingsWindowRect.width - 66f) * 0.5f;
        float left = 24f;
        float right = 42f + columnWidth;
        GUI.Label(new Rect(left, y + 42f, columnWidth, 22f), "CAMERA", CommanderUiTheme.Header);
        GUI.Label(new Rect(right, y + 42f, columnWidth, 22f), "COMMANDER ACTIONS", CommanderUiTheme.Header);
        float rowY = y + 68f;
        DrawBinding(new Rect(left, rowY, columnWidth, 32f), "Forward", "forward");
        DrawBinding(new Rect(left, rowY + 36f, columnWidth, 32f), "Backward", "backward");
        DrawBinding(new Rect(left, rowY + 72f, columnWidth, 32f), "Move left", "left");
        DrawBinding(new Rect(left, rowY + 108f, columnWidth, 32f), "Move right", "right");
        DrawBinding(new Rect(left, rowY + 144f, columnWidth, 32f), "Rotate left", "rotate_left");
        DrawBinding(new Rect(left, rowY + 180f, columnWidth, 32f), "Rotate right", "rotate_right");
        DrawBinding(new Rect(left, rowY + 216f, columnWidth, 32f), "Drag rotate", "rotate_drag");
        DrawBinding(new Rect(left, rowY + 252f, columnWidth, 32f), "Free look", "look");
        DrawBinding(new Rect(left, rowY + 288f, columnWidth, 32f), "Speed boost", "boost");
        DrawBinding(new Rect(left, rowY + 324f, columnWidth, 32f), "Wheel tilt", "tilt_modifier");
        Rect centerFollowRect = new(left, rowY + 360f, columnWidth, 32f);
        DrawBinding(centerFollowRect, "Center / follow", "center_follow");

        DrawBinding(new Rect(right, rowY, columnWidth, 32f), "Select / place", "primary");
        DrawBinding(new Rect(right, rowY + 36f, columnWidth, 32f), "Move / order", "secondary");
        DrawBinding(new Rect(right, rowY + 72f, columnWidth, 32f), "Add selection", "add_selection");
        DrawBinding(new Rect(right, rowY + 108f, columnWidth, 32f), "UI cycle", "toggle_ui");
        DrawBinding(new Rect(right, rowY + 144f, columnWidth, 32f), "Unit panel", "unit_panel");
        DrawBinding(new Rect(right, rowY + 180f, columnWidth, 32f), "Build menu", "build_menu");

        if (centerFollowRect.Contains(Event.current.mousePosition))
        {
            CommanderUiTheme.DrawHelpOverlay(
                new Rect(right, rowY + 180f, columnWidth, 68f),
                "Press briefly to center on the selected unit. Hold to center and follow it.");
        }

        if (GUI.Button(new Rect(left, y + 472f, columnWidth, 32f), "RESET CAMERA", CommanderUiTheme.Button))
        {
            ResetCameraBindings();
            bindingCapture = null;
        }
        if (GUI.Button(new Rect(right, y + 472f, columnWidth, 32f), "RESET ACTIONS", CommanderUiTheme.Button))
        {
            ResetActionBindings();
            bindingCapture = null;
        }
    }

    private void DrawBinding(Rect rect, string label, string binding)
    {
        float labelWidth = Mathf.Min(94f, rect.width * 0.36f);
        GUI.Label(new Rect(rect.x, rect.y, labelWidth, rect.height), label, CommanderUiTheme.Label);
        string buttonText = bindingCapture == binding ? "PRESS KEY..." : GetBinding(binding).ToString();
        if (GUI.Button(
            new Rect(rect.x + labelWidth, rect.y, rect.width - labelWidth - 34f, rect.height),
            buttonText,
            bindingCapture == binding ? CommanderUiTheme.SelectedButton : CommanderUiTheme.Button))
        {
            bindingCapture = binding;
        }
        if (GUI.Button(new Rect(rect.xMax - 28f, rect.y, 28f, rect.height), "X", CommanderUiTheme.Button))
        {
            SetBinding(binding, new KeyboardShortcut(KeyCode.None));
            bindingCapture = null;
        }
    }

    private void CaptureBindingInput()
    {
        if (bindingCapture == null)
        {
            return;
        }

        Event current = Event.current;
        KeyCode key;
        if (current.type == EventType.KeyDown)
        {
            if (current.keyCode == KeyCode.Escape)
            {
                bindingCapture = null;
                current.Use();
                return;
            }
            key = current.keyCode;
            if (key == KeyCode.None)
            {
                return;
            }
        }
        else if (current.type == EventType.MouseDown)
        {
            key = (KeyCode)((int)KeyCode.Mouse0 + current.button);
        }
        else
        {
            return;
        }

        List<KeyCode> modifiers = new();
        if (current.shift && key != KeyCode.LeftShift && key != KeyCode.RightShift) modifiers.Add(KeyCode.LeftShift);
        if (current.control && key != KeyCode.LeftControl && key != KeyCode.RightControl) modifiers.Add(KeyCode.LeftControl);
        if (current.alt && key != KeyCode.LeftAlt && key != KeyCode.RightAlt) modifiers.Add(KeyCode.LeftAlt);
        SetBinding(bindingCapture, new KeyboardShortcut(key, modifiers.ToArray()));
        bindingCapture = null;
        current.Use();
    }

    private static KeyboardShortcut GetBinding(string binding)
    {
        return binding switch
        {
            "forward" => CommanderSettings.CameraForward,
            "backward" => CommanderSettings.CameraBackward,
            "left" => CommanderSettings.CameraLeft,
            "right" => CommanderSettings.CameraRight,
            "rotate_left" => CommanderSettings.CameraRotateLeft,
            "rotate_right" => CommanderSettings.CameraRotateRight,
            "rotate_drag" => CommanderSettings.CameraRotateDrag,
            "forward_alt" => CommanderSettings.CameraForwardAlt,
            "look" => CommanderSettings.CameraFreeLook,
            "tilt_modifier" => CommanderSettings.CameraTiltModifier,
            "boost" => CommanderSettings.CameraBoost,
            "primary" => CommanderSettings.PrimaryAction,
            "secondary" => CommanderSettings.SecondaryAction,
            "add_selection" => CommanderSettings.AddToSelection,
            "center_follow" => CommanderSettings.CameraCenterFollow,
            "toggle_ui" => CommanderSettings.ToggleUi,
            "unit_panel" => CommanderSettings.UnitPanel,
            "build_menu" => CommanderSettings.BuildMenu,
            _ => new KeyboardShortcut(KeyCode.None)
        };
    }

    private static void SetBinding(string binding, KeyboardShortcut shortcut)
    {
        switch (binding)
        {
            case "forward": CommanderSettings.CameraForward = shortcut; break;
            case "backward": CommanderSettings.CameraBackward = shortcut; break;
            case "left": CommanderSettings.CameraLeft = shortcut; break;
            case "right": CommanderSettings.CameraRight = shortcut; break;
            case "rotate_left": CommanderSettings.CameraRotateLeft = shortcut; break;
            case "rotate_right": CommanderSettings.CameraRotateRight = shortcut; break;
            case "rotate_drag": CommanderSettings.CameraRotateDrag = shortcut; break;
            case "forward_alt": CommanderSettings.CameraForwardAlt = shortcut; break;
            case "look": CommanderSettings.CameraFreeLook = shortcut; break;
            case "tilt_modifier": CommanderSettings.CameraTiltModifier = shortcut; break;
            case "boost": CommanderSettings.CameraBoost = shortcut; break;
            case "primary": CommanderSettings.PrimaryAction = shortcut; break;
            case "secondary": CommanderSettings.SecondaryAction = shortcut; break;
            case "add_selection": CommanderSettings.AddToSelection = shortcut; break;
            case "center_follow": CommanderSettings.CameraCenterFollow = shortcut; break;
            case "toggle_ui": CommanderSettings.ToggleUi = shortcut; break;
            case "unit_panel": CommanderSettings.UnitPanel = shortcut; break;
            case "build_menu": CommanderSettings.BuildMenu = shortcut; break;
        }
    }

    private static void ResetCameraBindings()
    {
        CommanderSettings.CameraForward = new KeyboardShortcut(KeyCode.W);
        CommanderSettings.CameraBackward = new KeyboardShortcut(KeyCode.S);
        CommanderSettings.CameraLeft = new KeyboardShortcut(KeyCode.A);
        CommanderSettings.CameraRight = new KeyboardShortcut(KeyCode.D);
        CommanderSettings.CameraRotateLeft = new KeyboardShortcut(KeyCode.None);
        CommanderSettings.CameraRotateRight = new KeyboardShortcut(KeyCode.None);
        CommanderSettings.CameraRotateDrag = new KeyboardShortcut(KeyCode.Mouse2);
        CommanderSettings.CameraForwardAlt = new KeyboardShortcut(KeyCode.UpArrow);
        CommanderSettings.CameraFreeLook = new KeyboardShortcut(KeyCode.Mouse2, new[] { KeyCode.LeftAlt });
        CommanderSettings.CameraTiltModifier = new KeyboardShortcut(KeyCode.LeftAlt);
        CommanderSettings.CameraBoost = new KeyboardShortcut(KeyCode.LeftShift);
        CommanderSettings.CameraCenterFollow = new KeyboardShortcut(KeyCode.Space);
    }

    private static void ResetActionBindings()
    {
        CommanderSettings.UnitPanel = new KeyboardShortcut(KeyCode.I);
        CommanderSettings.BuildMenu = new KeyboardShortcut(KeyCode.B);
        CommanderSettings.PrimaryAction = new KeyboardShortcut(KeyCode.Mouse0);
        CommanderSettings.SecondaryAction = new KeyboardShortcut(KeyCode.Mouse1);
        CommanderSettings.AddToSelection = new KeyboardShortcut(KeyCode.LeftShift);
        CommanderSettings.ToggleUi = new KeyboardShortcut(KeyCode.U);
    }
}
