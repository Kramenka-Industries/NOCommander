using System.Reflection;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;
using UnityEngine.UI;

namespace NuclearOptionCommander;

internal sealed class CommanderTacticalMapService
{
    private const float TacticalMapSize = 675f;
    private const float TacticalMapMargin = 12f;
    private const float ControlStripHeight = 26f;

    /// <summary>The flare strip sits under the camera strip (M11-E): four type buttons plus the message field.</summary>
    private const float FlareStripHeight = 26f;

    private static readonly MethodInfo? JumpCameraToMethod = AccessTools.Method(typeof(DynamicMap), "JumpCameraTo");

    private readonly CommanderCameraFollowService cameraFollowService;
    private readonly CommanderMapClickTracker cameraJumpTracker = new();
    private readonly Vector3[] mapCorners = new Vector3[4];
    private DynamicMap? activeMap;
    private bool tacticalOpen;
    private Rect mapWindowRect;
    private GameObject? hiddenVirtualMfd;
    private bool virtualMfdWasActive;
    private bool restoreTacticalAfterFullscreen;
    private int suppressExtraUiFrame = -1;
    private float lastAppliedUiScale = -1f;
    private bool flareMessageOpen;
    private string flareMessage = string.Empty;
    private Vector2 lastAppliedMapPosition = new(float.NaN, float.NaN);

    internal static CommanderTacticalMapService? Instance { get; private set; }
    internal static bool AllowCommanderMapJump { get; private set; }
    internal bool IsOpen => tacticalOpen && DynamicMap.mapMaximized;
    internal bool IsFullscreenOpen => !tacticalOpen && DynamicMap.mapMaximized;
    internal bool SuppressMapFollow { get; set; }
    internal bool SuppressExtraUiThisFrame => suppressExtraUiFrame == Time.frameCount;

    /// <summary>
    /// True when a map is showing - the docked tactical map or the base game's fullscreen map - and the cursor is
    /// inside the map rectangle itself (not the camera or flare strips under it). This is the region a click
    /// projects to a world point, so it is what the order routing reads (M12-B, O36).
    /// </summary>
    internal bool IsCursorOnMap(Vector2 screenPoint)
    {
        DynamicMap? dynamicMap = SceneSingleton<DynamicMap>.i;
        if (dynamicMap == null || !DynamicMap.mapMaximized || (!IsOpen && !IsFullscreenOpen))
        {
            return false;
        }

        if (IsOpen)
        {
            Vector2 guiPoint = CommanderUiScale.ScreenToMapGui(screenPoint);
            return mapWindowRect.Contains(guiPoint);
        }

        return dynamicMap.IsCursorInMapRectangle();
    }

    /// <summary>
    /// The world point under the map cursor: the projected coordinates when a map is showing and the cursor is on
    /// it (M12-B). A map pixel carries no ground/water split, so callers hand the same point to ground and naval
    /// orders alike, exactly like a right click on the map always did.
    /// </summary>
    internal bool TryGetMapCursorPoint(Vector2 screenPoint, out GlobalPosition position)
    {
        position = default;
        if (!IsCursorOnMap(screenPoint))
        {
            return false;
        }

        DynamicMap? dynamicMap = SceneSingleton<DynamicMap>.i;
        return dynamicMap != null && dynamicMap.TryGetCursorCoordinates(out position);
    }

    internal bool ContainsScreenPoint(Vector2 screenPoint)
    {
        Vector2 guiPoint = CommanderUiScale.ScreenToMapGui(screenPoint);
        if (IsOpen)
        {
            return mapWindowRect.Contains(guiPoint) || CameraStripRect().Contains(guiPoint) || FlareStripRect().Contains(guiPoint);
        }

        return !DynamicMap.mapMaximized
            && new Rect(CommanderUiScale.MapWidth - 86f, TopInset, 74f, 38f).Contains(guiPoint);
    }

    internal CommanderTacticalMapService(CommanderCameraFollowService cameraFollowService)
    {
        this.cameraFollowService = cameraFollowService;
        Instance = this;
    }

    internal void Toggle()
    {
        if (IsOpen)
        {
            Close();
        }
        else
        {
            Open();
        }
    }

    internal bool HandleMapKey()
    {
        if (IsOpen)
        {
            bool opened = OpenFullscreen();
            restoreTacticalAfterFullscreen = opened;
            return opened;
        }

        if (restoreTacticalAfterFullscreen && IsFullscreenOpen)
        {
            RestoreTacticalMap();
            return true;
        }

        return false;
    }

    internal bool Open()
    {
        DynamicMap? dynamicMap = SceneSingleton<DynamicMap>.i;
        if (dynamicMap == null)
        {
            return false;
        }

        DynamicMap.AllowedToOpen = true;
        if (!DynamicMap.mapMaximized)
        {
            dynamicMap.Maximize();
        }

        activeMap = dynamicMap;
        tacticalOpen = true;
        cameraJumpTracker.Reset();
        ApplyLayout();
        HideFullMapPanels();
        return true;
    }

    internal bool OpenFullscreen()
    {
        if (IsOpen)
        {
            Close();
        }

        DynamicMap? dynamicMap = SceneSingleton<DynamicMap>.i;
        if (dynamicMap == null)
        {
            return false;
        }

        RestoreVirtualMfd();
        RestoreScale(dynamicMap);
        DynamicMap.AllowedToOpen = true;
        if (!DynamicMap.mapMaximized)
        {
            dynamicMap.Maximize();
        }

        activeMap = dynamicMap;
        tacticalOpen = false;
        return DynamicMap.mapMaximized;
    }

    internal void Close()
    {
        DynamicMap? dynamicMap = activeMap ?? SceneSingleton<DynamicMap>.i;
        RestoreScale(dynamicMap);
        RestoreVirtualMfd();
        if (dynamicMap != null && DynamicMap.mapMaximized)
        {
            dynamicMap.Minimize();
        }

        tacticalOpen = false;
        SuppressMapFollow = false;
        activeMap = null;
        cameraJumpTracker.Reset();
        flareMessageOpen = false;
        flareMessage = string.Empty;
        restoreTacticalAfterFullscreen = false;
    }

    internal void CloseFullscreen()
    {
        DynamicMap? dynamicMap = activeMap ?? SceneSingleton<DynamicMap>.i;
        RestoreScale(dynamicMap);
        RestoreVirtualMfd();
        if (dynamicMap != null && DynamicMap.mapMaximized)
        {
            dynamicMap.Minimize();
        }

        tacticalOpen = false;
        SuppressMapFollow = false;
        activeMap = null;
    }

    internal void Tick()
    {
        if (restoreTacticalAfterFullscreen && IsFullscreenOpen && CommanderGameInput.CancelDown)
        {
            suppressExtraUiFrame = Time.frameCount;
            RestoreTacticalMap();
            return;
        }

        if (restoreTacticalAfterFullscreen && !DynamicMap.mapMaximized)
        {
            restoreTacticalAfterFullscreen = false;
        }

        if (!tacticalOpen)
        {
            // The base game re-maximizes the map when the pause menu closes (GameplayUI on resume). While Commander
            // mode is on and the map is meant to be docked, take it back to the top-right panel instead of leaving
            // it in fullscreen. A deliberate fullscreen (map key, naval rally pick) has activeMap set, so it is not
            // affected.
            if (DynamicMap.mapMaximized
                && activeMap == null
                && !restoreTacticalAfterFullscreen
                && CommanderPlugin.Instance?.IsCommanderModeActive == true
                && CommanderOverlayUi.Instance?.ShowTacticalMapUi == true)
            {
                Open();
            }

            return;
        }

        if (!DynamicMap.mapMaximized || activeMap == null)
        {
            tacticalOpen = false;
            SuppressMapFollow = false;
            activeMap = null;
            cameraJumpTracker.Reset();
            return;
        }

        // Fixed panel: docked at the top right below the HUD top bar every frame, so it can never drift.
        mapWindowRect = new Rect(
            CommanderUiScale.MapWidth - TacticalMapMargin - TacticalMapSize,
            TopInset,
            TacticalMapSize,
            TacticalMapSize);
        mapWindowRect = ClampMapWindow(mapWindowRect);
        if (!Mathf.Approximately(lastAppliedUiScale, CommanderUiScale.MapScale)
            || lastAppliedMapPosition != mapWindowRect.position)
        {
            ApplyLayout();
        }
        HideFullMapPanels();

        // While a flare or an order is being placed the map click belongs to that pick, so it must not jump the
        // camera as well (M11-E for the flare, M12-B for the order/reinforce/relocate picks).
        if (!SuppressMapFollow
            && !CommanderFlareService.IsAwaitingPoint
            && !IsPickModeActive()
            && cameraJumpTracker.Tick(activeMap, out GlobalPosition position))
        {
            // A left click on an icon selects its unit (M12-C, O37) - Shift toggles, Ctrl takes the whole type; an
            // empty map click keeps jumping the camera there.
            if (CommanderGameAccess.TryGetSelectableAtMapCursor(Input.mousePosition, CommanderGameAccess.GetLocalHq(), out Unit picked))
            {
                HandleMapIconClick(picked);
            }
            else
            {
                JumpCameraTo(position);
            }
        }
    }

    /// <summary>
    /// Selects the unit whose icon was left-clicked on the tactical map (M12-C): Shift toggles it in the selection,
    /// Ctrl takes every friendly unit of that type, a plain click selects just it.
    /// </summary>
    private static void HandleMapIconClick(Unit picked)
    {
        CommanderSelectionService? selection = CommanderSelectionService.Instance;
        if (selection == null)
        {
            return;
        }

        bool sameType = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        if (sameType)
        {
            selection.SelectUnitsOfTypeOnMap(picked);
            return;
        }

        selection.SelectUnit(picked, CommanderSettings.AddToSelection.IsPressed());
    }

    /// <summary>True while the player is placing an order, a reinforcement or a trailer relocation on the map.</summary>
    private static bool IsPickModeActive()
    {
        return CommanderOrderTargetService.Instance?.IsAwaitingTarget == true
            || CommanderReinforceService.Instance?.IsAwaitingTarget == true
            || CommanderMobileEmplacementService.Instance?.AwaitingDestination == true
            || CommanderBuildService.Instance?.IsPlacing == true;
    }

    internal void DrawControls()
    {
        CommanderUiTheme.Ensure();
        if (!IsOpen)
        {
            if (!DynamicMap.mapMaximized)
            {
                Rect launcher = new(CommanderUiScale.MapWidth - 86f, TopInset, 74f, 38f);
                if (GUI.Button(launcher, "MAP  <", CommanderUiTheme.PrimaryButton))
                {
                    Open();
                }
            }
            return;
        }

        Rect mapRect = GetMapGuiRect();
        CommanderUiTheme.DrawFrame(new Rect(mapRect.x - 2f, mapRect.y - 2f, mapRect.width + 4f, mapRect.height + 4f));
        CommanderAlertService.DrawMapPings(this, mapRect);
        CommanderFlareService.DrawMapPings(this, mapRect);

        // No header bar any more (owner feedback): the map is the panel, and the camera controls are a compact
        // strip directly under it - outside the map rectangle, so a button click is never also a map click.
        // Closing the map is the map key (M), as before.
        DrawCameraStrip(mapRect);
        DrawFlareStrip();
    }

    private void DrawCameraStrip(Rect mapRect)
    {
        Rect strip = CameraStripRect();
        GUI.Box(strip, string.Empty, CommanderUiTheme.Panel);

        bool oldEnabled = GUI.enabled;
        float buttonWidth = (strip.width - 46f - 8f) / 3f;
        GUI.Label(new Rect(strip.x + 4f, strip.y + 1f, 38f, ControlStripHeight - 2f), "CAM", CommanderUiTheme.MutedLabel);

        GUI.enabled = oldEnabled && cameraFollowService.CanFollow;
        if (GUI.Button(new Rect(strip.x + 42f, strip.y + 2f, buttonWidth, ControlStripHeight - 4f),
            cameraFollowService.Enabled ? "FOLLOW ON" : "FOLLOW",
            cameraFollowService.Enabled ? CommanderUiTheme.SelectedButton : CommanderUiTheme.Button))
        {
            cameraFollowService.Toggle();
        }
        if (GUI.Button(new Rect(strip.x + 46f + buttonWidth, strip.y + 2f, buttonWidth, ControlStripHeight - 4f),
            "CENTER", CommanderUiTheme.Button))
        {
            cameraFollowService.CenterOnSelection();
        }
        if (GUI.Button(new Rect(strip.x + 50f + buttonWidth * 2f, strip.y + 2f, buttonWidth, ControlStripHeight - 4f),
            cameraFollowService.PovMode ? "POV ON" : "POV",
            cameraFollowService.PovMode ? CommanderUiTheme.SelectedButton : CommanderUiTheme.Button))
        {
            cameraFollowService.TogglePov();
        }
        GUI.enabled = oldEnabled;
    }

    private Rect CameraStripRect()
    {
        return new Rect(mapWindowRect.x, mapWindowRect.yMax + 4f, mapWindowRect.width, ControlStripHeight);
    }

    private Rect FlareStripRect()
    {
        return new Rect(
            mapWindowRect.x,
            mapWindowRect.yMax + 4f + ControlStripHeight + 4f,
            mapWindowRect.width,
            FlareStripHeight);
    }

    /// <summary>
    /// The flare buttons under the camera strip (M11-E, O13): the three preset types and a custom message. Pressing
    /// one arms the placement (the next map or ground click fires it); the armed button stays lit, and RMB/ESC
    /// cancels. The message field is a one-line text input drawn in the strip next to the buttons.
    /// </summary>
    private void DrawFlareStrip()
    {
        Rect strip = FlareStripRect();
        GUI.Box(strip, string.Empty, CommanderUiTheme.Panel);

        bool oldEnabled = GUI.enabled;
        float buttonWidth = (strip.width - 46f - 8f) / 4f;
        GUI.Label(new Rect(strip.x + 4f, strip.y + 1f, 38f, FlareStripHeight - 2f), "FLARE", CommanderUiTheme.MutedLabel);

        DrawFlareButton(new Rect(strip.x + 42f, strip.y + 2f, buttonWidth, FlareStripHeight - 4f), CommanderFlareKind.Attack);
        DrawFlareButton(new Rect(strip.x + 46f + buttonWidth, strip.y + 2f, buttonWidth, FlareStripHeight - 4f), CommanderFlareKind.Defence);
        DrawFlareButton(new Rect(strip.x + 50f + buttonWidth * 2f, strip.y + 2f, buttonWidth, FlareStripHeight - 4f), CommanderFlareKind.Help);
        DrawFlareButton(new Rect(strip.x + 54f + buttonWidth * 3f, strip.y + 2f, buttonWidth, FlareStripHeight - 4f), CommanderFlareKind.Message);
        GUI.enabled = oldEnabled;

        float nextRow = strip.yMax + 2f;
        if (flareMessageOpen)
        {
            nextRow = DrawFlareMessageRow(strip);
        }

        if (CommanderFlareService.IsAwaitingPoint)
        {
            string hint = CommanderFlareService.AwaitingText.Length > 0
                ? $"PLACE \"{CommanderFlareService.AwaitingText}\" - click the map or the ground, RMB cancels"
                : "PLACE ON THE MAP OR THE GROUND - RMB cancels";
            GUI.Label(new Rect(strip.x + 4f, nextRow, strip.width, 18f), hint, CommanderUiTheme.MutedLabel);
        }
    }

    /// <summary>
    /// The custom-message row (M11-E): a one-line text field and a SEND button that arms the message flare with that
    /// text. Drawn under the flare strip while the MESSAGE button is on, and it returns the y the hint goes at.
    /// </summary>
    private float DrawFlareMessageRow(Rect strip)
    {
        float y = strip.yMax + 2f;
        Rect row = new(strip.x, y, strip.width, FlareStripHeight);
        GUI.Box(row, string.Empty, CommanderUiTheme.Panel);
        Rect field = new(row.x + 4f, row.y + 2f, row.width - 74f, FlareStripHeight - 4f);
        flareMessage = GUI.TextField(field, flareMessage, CommanderState.MaxFlareTextLength - 1);
        if (GUI.Button(new Rect(row.xMax - 66f, row.y + 2f, 62f, FlareStripHeight - 4f), "SEND", CommanderUiTheme.PrimaryButton))
        {
            string message = CommanderState.Clamp(flareMessage, CommanderState.MaxFlareTextLength);
            CommanderFlareService.CancelPlacement();
            CommanderFlareService.BeginPlacement(CommanderFlareKind.Message, message);
            flareMessageOpen = false;
        }

        return y + FlareStripHeight + 2f;
    }

    private void DrawFlareButton(Rect rect, byte kind)
    {
        GUI.enabled = true;
        if (GUI.Button(rect, CommanderFlareKind.Describe(kind), CommanderFlareService.AwaitingKind == kind ? CommanderUiTheme.SelectedButton : CommanderUiTheme.Button))
        {
            CommanderFlareService.CancelPlacement();
            if (kind == CommanderFlareKind.Message)
            {
                flareMessageOpen = !flareMessageOpen;
                return;
            }

            CommanderFlareService.BeginPlacement(kind, CommanderFlareKind.Describe(kind));
        }
    }

    internal void ResetSession()
    {
        RestoreScale(activeMap);
        RestoreVirtualMfd();
        tacticalOpen = false;
        SuppressMapFollow = false;
        activeMap = null;
        cameraJumpTracker.Reset();
        flareMessageOpen = false;
        flareMessage = string.Empty;
        restoreTacticalAfterFullscreen = false;
        suppressExtraUiFrame = -1;
        lastAppliedUiScale = -1f;
        lastAppliedMapPosition = new Vector2(float.NaN, float.NaN);
    }

    /// <summary>
    /// Converts a world position into the tactical map's GUI point (the inverse of the base game's cursor-to-world
    /// mapping used in <see cref="DynamicMap.GetCursorCoordinates"/>), for drawing pings on the map (UI-3).
    /// </summary>
    internal bool TryWorldToMapGui(GlobalPosition position, out Vector2 guiPoint)
    {
        guiPoint = default;
        DynamicMap? map = activeMap ?? SceneSingleton<DynamicMap>.i;
        if (map == null || map.mapImage == null || map.mapDimension <= 0.01f)
        {
            return false;
        }

        float imageScale = map.mapImage.transform.lossyScale.x;
        if (Mathf.Abs(imageScale) < 0.0001f)
        {
            return false;
        }

        float factor = 900f * imageScale / map.mapDimension;
        Vector3 imagePosition = map.mapImage.transform.position;
        Vector2 screen = new(imagePosition.x + position.x * factor, imagePosition.y + position.z * factor);
        guiPoint = CommanderUiScale.ScreenToMapGui(screen);
        return CommanderUiScale.IsFinite(guiPoint.x) && CommanderUiScale.IsFinite(guiPoint.y);
    }

    internal bool JumpCameraToPosition(GlobalPosition position)
    {
        DynamicMap? dynamicMap = activeMap ?? SceneSingleton<DynamicMap>.i;
        if (dynamicMap == null || JumpCameraToMethod == null)
        {
            return false;
        }

        AllowCommanderMapJump = true;
        try
        {
            JumpCameraToMethod.Invoke(dynamicMap, new object[] { position });
            return true;
        }
        finally
        {
            AllowCommanderMapJump = false;
        }
    }

    private void RestoreTacticalMap()
    {
        restoreTacticalAfterFullscreen = false;
        CloseFullscreen();
        Open();
    }


    private Rect GetMapGuiRect()
    {
        return new Rect(mapWindowRect.x, mapWindowRect.y, TacticalMapSize, TacticalMapSize);
    }


    private void ApplyLayout()
    {
        if (activeMap == null)
        {
            return;
        }

        Rect mapRect = GetMapGuiRect();
        RectTransform rectTransform = activeMap.GetComponent<RectTransform>();
        rectTransform.localScale = Vector3.one;
        RectTransform measuredTransform = activeMap.mapBackground != null
            ? activeMap.mapBackground.rectTransform
            : rectTransform;
        measuredTransform.GetWorldCorners(mapCorners);
        Vector2 bottomLeft = RectTransformUtility.WorldToScreenPoint(null, mapCorners[0]);
        Vector2 bottomRight = RectTransformUtility.WorldToScreenPoint(null, mapCorners[3]);
        float sourcePixelSize = Mathf.Max(Vector2.Distance(bottomLeft, bottomRight), 1f);
        float scale = TacticalMapSize * CommanderUiScale.MapScale / sourcePixelSize;
        rectTransform.localScale = Vector3.one * scale;
        Vector2 screenCenter = CommanderUiScale.MapGuiToScreen(mapRect.center);
        rectTransform.position = new Vector3(
            screenCenter.x,
            screenCenter.y,
            rectTransform.position.z);
        lastAppliedUiScale = CommanderUiScale.MapScale;
        lastAppliedMapPosition = mapWindowRect.position;
    }

    /// <summary>
    /// The top edge the map may not cross, in map units: the HUD top bar is drawn at the HUD scale, so its height
    /// has to be converted into this (unscaled) space, or the map would slide under the bar.
    /// </summary>
    private static float TopInset => CommanderHudLayout.TopBarHeight * CommanderUiScale.Scale / CommanderUiScale.MapScale + TacticalMapMargin;

    /// <summary>Clamps in map space, which has no HudScale in it.</summary>
    private static Rect ClampMapWindow(Rect rect)
    {
        float top = TopInset;
        rect.width = Mathf.Min(rect.width, Mathf.Max(160f, CommanderUiScale.MapWidth - TacticalMapMargin * 2f));
        // Room for the camera strip under the map as well.
        float bottomInset = TacticalMapMargin + ControlStripHeight + 4f;
        rect.height = Mathf.Min(rect.height, Mathf.Max(120f, CommanderUiScale.MapHeight - top - bottomInset));
        rect.x = Mathf.Clamp(rect.x, TacticalMapMargin, Mathf.Max(TacticalMapMargin, CommanderUiScale.MapWidth - rect.width - TacticalMapMargin));
        rect.y = Mathf.Clamp(rect.y, top, Mathf.Max(top, CommanderUiScale.MapHeight - rect.height - bottomInset));
        return rect;
    }

    private void JumpCameraTo(GlobalPosition position)
    {
        JumpCameraToPosition(position);
    }

    private static void RestoreScale(DynamicMap? dynamicMap)
    {
        if (dynamicMap != null)
        {
            dynamicMap.GetComponent<RectTransform>().localScale = Vector3.one;
        }
    }

    private static void HideFullMapPanels()
    {
        GameplayUI? gameplayUi = SceneSingleton<GameplayUI>.i;
        gameplayUi?.HideSelectAirbase();
        gameplayUi?.HideSpectatorPanel();
        Instance?.HideVirtualMfd();
    }

    private void HideVirtualMfd()
    {
        GameObject? virtualMfd = SceneSingleton<MapOptions>.i?.screen?.virtualMFD?.gameObject;
        if (virtualMfd == null)
        {
            return;
        }

        if (hiddenVirtualMfd != virtualMfd)
        {
            RestoreVirtualMfd();
            hiddenVirtualMfd = virtualMfd;
            virtualMfdWasActive = virtualMfd.activeSelf;
        }
        virtualMfd.SetActive(false);
    }

    private void RestoreVirtualMfd()
    {
        if (hiddenVirtualMfd != null)
        {
            hiddenVirtualMfd.SetActive(virtualMfdWasActive);
        }
        hiddenVirtualMfd = null;
        virtualMfdWasActive = false;
    }
}
