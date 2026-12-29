using UnityEngine;
using UnityEngine.SceneManagement;

namespace NuclearOptionCommander;

internal sealed class CommanderModeController : MonoBehaviour
{
    private CommanderCameraController? cameraController;
    private CommanderCursorController? cursorController;
    private CommanderSelectionService? selectionService;
    private CommanderCameraFollowService? cameraFollowService;
    private CommanderPovCrewUi? povCrewUi;
    private CommanderTacticalMapService? tacticalMapService;
    private CommanderRadarService? radarService;
    private CommanderMobileEmplacementService? mobileEmplacementService;
    private CommanderDirectPathService? directPathService;
    private CommanderRepairService? repairService;
    private CommanderNavalPurchaseService? navalPurchaseService;
    private CommanderSpawnService? spawnService;
    private CommanderMarkerService? markerService;
    private CommanderMoveService? moveService;
    private CommanderOverlayUi? overlayUi;
    private CommanderInputController? inputController;
    private CommanderPersistentOperations? persistentOperations;
    private float nextInactiveEntryProbeAt;
    private bool aircraftSelectionMenuPresent;
    private bool startingDepotFocused;

    internal bool IsActive { get; private set; }

    private void Awake()
    {
        CommanderUiScale.ApplyResolutionPreset();
        cameraController = new CommanderCameraController();
        cursorController = new CommanderCursorController();
        selectionService = new CommanderSelectionService();
        cameraFollowService = new CommanderCameraFollowService(selectionService);
        povCrewUi = new CommanderPovCrewUi(cameraFollowService);
        tacticalMapService = new CommanderTacticalMapService(cameraFollowService);
        radarService = new CommanderRadarService(selectionService);
        mobileEmplacementService = new CommanderMobileEmplacementService(selectionService);
        directPathService = new CommanderDirectPathService();
        repairService = new CommanderRepairService();
        navalPurchaseService = new CommanderNavalPurchaseService(tacticalMapService);
        spawnService = new CommanderSpawnService(selectionService, tacticalMapService);
        persistentOperations = new CommanderPersistentOperations(mobileEmplacementService);
        markerService = new CommanderMarkerService(selectionService);
        moveService = new CommanderMoveService(selectionService);
        overlayUi = new CommanderOverlayUi(
            selectionService,
            moveService,
            spawnService,
            radarService,
            mobileEmplacementService,
            repairService,
            navalPurchaseService,
            () => Deactivate());
        inputController = new CommanderInputController(
            overlayUi,
            selectionService,
            spawnService,
            markerService,
            moveService,
            tacticalMapService,
            mobileEmplacementService);
        inputController.SetPovCrewUi(povCrewUi);
        SceneManager.activeSceneChanged += OnActiveSceneChanged;
    }

    private void Update()
    {
        CommanderUiScale.RefreshResolutionPreset();
        CommanderStateService.Tick();
        if (CommanderFeatureGate.AdvancedFeaturesEnabled)
        {
            persistentOperations?.Tick();
        }
        if (!IsActive)
        {
            return;
        }

        if (CommanderShortcutInput.IsDown(CommanderSettings.ToggleUi))
        {
            overlayUi?.ToggleScreenshotUi();
        }

        if (IsPlayerInOperationalAircraft())
        {
            Deactivate(restorePreviousCamera: false);
            return;
        }

        cursorController?.Tick();
        selectionService?.Tick();
        cameraFollowService?.Tick();
        moveService?.Tick();
        CommanderLineOfFireService.Tick(selectionService);
        overlayUi?.TickUnitPanel(selectionService);
        markerService?.Tick();
        tacticalMapService?.Tick();
        if (CommanderFeatureGate.AdvancedFeaturesEnabled)
        {
            radarService?.Tick();
            mobileEmplacementService?.TickActive();
            navalPurchaseService?.TickActive();
            spawnService?.TickActive();
        }
        overlayUi?.Tick();
        inputController?.Tick();
    }

    private void FixedUpdate()
    {
        if (IsActive)
        {
            cameraFollowService?.FixedTick();
        }
    }

    private void OnGUI()
    {
        Matrix4x4 previousMatrix = CommanderUiScale.Begin();
        try
        {
            if (!IsActive)
            {
                if (ShouldShowCommanderEntry())
                {
                    overlayUi?.DrawInactiveLauncher(Activate);
                }
                return;
            }

            overlayUi?.Draw();
            if (overlayUi?.CommanderUiHidden != true)
            {
                povCrewUi?.Draw();
            }
            if (inputController != null && inputController.IsBoxSelecting)
            {
                DrawBoxSelection(inputController.BoxSelectionScreenRect);
            }
        }
        finally
        {
            CommanderUiScale.End(previousMatrix);
        }

        // The tactical map keeps its own scale (resolution preset only, no HudScale): it was sized for that and
        // scaling it made it swallow the screen. Drawn after the HUD block so it is not behind the top bar.
        if (IsActive && overlayUi?.ShowTacticalMapUi == true)
        {
            Matrix4x4 previousMapMatrix = CommanderUiScale.BeginMap();
            try
            {
                tacticalMapService?.DrawControls();
            }
            finally
            {
                CommanderUiScale.End(previousMapMatrix);
            }
        }
    }

    private bool ShouldShowCommanderEntry()
    {
        if (IsPlayerInOperationalAircraft()
            || (GameManager.gameState != GameState.SinglePlayer && GameManager.gameState != GameState.Multiplayer))
        {
            return false;
        }

        if (DynamicMap.mapMaximized)
        {
            return true;
        }

        if (Time.unscaledTime >= nextInactiveEntryProbeAt)
        {
            nextInactiveEntryProbeAt = Time.unscaledTime + 0.75f;
            aircraftSelectionMenuPresent = UnityEngine.Object.FindFirstObjectByType<AircraftSelectionMenu>() != null;
        }
        return aircraftSelectionMenuPresent;
    }

    private void OnDisable()
    {
        Deactivate();
    }

    private void OnDestroy()
    {
        SceneManager.activeSceneChanged -= OnActiveSceneChanged;
        Deactivate(restorePreviousCamera: false);
    }

    private void OnApplicationQuit()
    {
        Deactivate();
    }

    internal void Toggle()
    {
        if (IsActive)
        {
            Deactivate();
            return;
        }

        Activate();
    }

    private void Activate()
    {
        if (IsActive)
        {
            return;
        }

        if (IsPlayerInOperationalAircraft())
        {
            CommanderPlugin.Log.LogWarning("Commander mode is only available while the player is outside an aircraft.");
            return;
        }

        AircraftSelectionMenu? aircraftSelectionMenu = UnityEngine.Object.FindFirstObjectByType<AircraftSelectionMenu>();
        if (aircraftSelectionMenu != null && aircraftSelectionMenu.gameObject.activeInHierarchy)
        {
            aircraftSelectionMenu.ReturnToMap();
        }

        if (cameraController == null || !cameraController.TryActivate())
        {
            CommanderPlugin.Log.LogWarning("Commander mode could not start because the free camera is not available yet.");
            return;
        }

        CommanderFeatureGate.RefreshMission();
        cursorController?.Activate();
        IsActive = true;

        // The CMD button takes the Commander seat when it is free, and snaps the camera to an RTS top-down view
        // (U11). If somebody else already holds the seat the button is greyed out, so this only ever fails when
        // the state has not arrived yet - the claim is refused on the server and the player still gets the view.
        if (!CommanderStateService.IsLocalOwner && !CommanderStateService.IsSeatHeldByOther)
        {
            CommanderStateService.RequestClaim();
        }

        cameraController.SnapToTopDown();
        if (!startingDepotFocused)
        {
            startingDepotFocused = FocusStartingDepot();
        }

        selectionService?.Activate();
        markerService?.Activate();
        if (CommanderFeatureGate.AdvancedFeaturesEnabled)
        {
            ActivateAdvancedServices();
        }
        overlayUi?.Activate();
        if (CommanderFeatureGate.AdvancedFeaturesEnabled
            && overlayUi?.ShowTacticalMapUi == true)
        {
            tacticalMapService?.Open();
        }
        CommanderPlugin.Log.LogInfo(
            $"Commander mode enabled: mission={CommanderFeatureGate.MissionName}, features={(CommanderFeatureGate.AdvancedFeaturesEnabled ? "full" : "core")}.");
    }

    /// <summary>
    /// The first CMD entry of a mission centres the view on the friendly vehicle depot that spawns the starting
    /// force, so the player immediately sees where their initial units come from.
    /// </summary>
    private bool FocusStartingDepot()
    {
        FactionHQ? hq = CommanderGameAccess.GetLocalHq();
        VehicleDepot? depot = CommanderStartingForceService.FindSpawnDepot(hq!);
        if (depot == null)
        {
            return false;
        }

        Vector3 depotPosition = CommanderGameAccess.GetDepotSpawnPosition(depot);
        return cameraController != null && cameraController.FocusOn(depotPosition);
    }

    private void UnlockAdvancedFeatures()
    {
        if (CommanderFeatureGate.AdvancedFeaturesEnabled)
        {
            return;
        }

        CommanderFeatureGate.UnlockAdvancedFeatures();
        if (IsActive)
        {
            ActivateAdvancedServices();
            if (overlayUi?.ShowTacticalMapUi == true)
            {
                tacticalMapService?.Open();
            }
        }
        CommanderPlugin.Log.LogWarning(
            $"Advanced Commander features manually unlocked for mission '{CommanderFeatureGate.MissionName}'.");
    }

    private void ActivateAdvancedServices()
    {
        radarService?.Activate();
        mobileEmplacementService?.Activate();
        navalPurchaseService?.Activate();
        spawnService?.Activate();
    }

    private void Deactivate(bool restorePreviousCamera = true)
    {
        if (!IsActive)
        {
            return;
        }

        IsActive = false;
        selectionService?.Deactivate();
        cameraFollowService?.Disable();
        markerService?.Deactivate();
        radarService?.Deactivate();
        mobileEmplacementService?.Deactivate();
        directPathService?.Deactivate();
        navalPurchaseService?.Deactivate();
        spawnService?.Deactivate();
        overlayUi?.Deactivate();
        tacticalMapService?.Close();
        cursorController?.Deactivate();
        cameraController?.Deactivate(restorePreviousCamera);
        CommanderPlugin.Log.LogInfo("Commander mode disabled.");
    }

    private static bool IsPlayerInOperationalAircraft()
    {
        return GameManager.GetLocalAircraft(out Aircraft aircraft)
            && aircraft != null
            && !aircraft.disabled;
    }

    private void OnActiveSceneChanged(Scene previousScene, Scene newScene)
    {
        Deactivate(restorePreviousCamera: false);
        CommanderStateService.ResetSession();
        CommanderFeatureGate.ResetSession();
        selectionService?.ResetSession();
        cameraFollowService?.Disable();
        tacticalMapService?.ResetSession();
        radarService?.ResetSession();
        mobileEmplacementService?.ResetSession();
        directPathService?.ResetSession();
        repairService?.ResetSession();
        navalPurchaseService?.ResetSession();
        aircraftSelectionMenuPresent = false;
        startingDepotFocused = false;
        nextInactiveEntryProbeAt = 0f;
        spawnService?.ResetSession();
    }

    private static void DrawBoxSelection(Rect screenRect)
    {
        CommanderUiTheme.Ensure();
        // Convert screen rect (Y=0 bottom) to GUI rect (Y=0 top, scaled)
        float xMin = screenRect.xMin;
        float xMax = screenRect.xMax;
        float yMin = screenRect.yMin;
        float yMax = screenRect.yMax;
        Vector2 topLeft = CommanderUiScale.ScreenToGui(new Vector2(xMin, yMax));
        Vector2 bottomRight = CommanderUiScale.ScreenToGui(new Vector2(xMax, yMin));
        Rect guiRect = new(topLeft.x, topLeft.y, bottomRight.x - topLeft.x, bottomRight.y - topLeft.y);

        Color previous = GUI.color;
        GUI.color = new Color(0.2f, 0.85f, 0.82f, 0.15f);
        GUI.DrawTexture(guiRect, CommanderUiTheme.BorderTexture);
        GUI.color = new Color(0.2f, 0.85f, 0.82f, 0.8f);
        CommanderUiTheme.DrawFrame(guiRect, 1f);
        GUI.color = previous;
    }

}
