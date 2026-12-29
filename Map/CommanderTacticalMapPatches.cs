using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;

namespace NuclearOptionCommander;

[HarmonyPatch(typeof(DynamicMap), "MapControls")]
internal static class CommanderTacticalMapControlsPatch
{
    private static readonly AccessTools.FieldRef<DynamicMap, bool> FollowingCamera =
        AccessTools.FieldRefAccess<DynamicMap, bool>("followingCamera");
    private static readonly AccessTools.FieldRef<DynamicMap, Vector2> PositionOffset =
        AccessTools.FieldRefAccess<DynamicMap, Vector2>("positionOffset");
    private static readonly AccessTools.FieldRef<DynamicMap, Vector2> StationaryOffset =
        AccessTools.FieldRefAccess<DynamicMap, Vector2>("stationaryOffset");
    private static readonly AccessTools.FieldRef<DynamicMap, float> MapMoveMaxJumpSpeed =
        AccessTools.FieldRefAccess<DynamicMap, float>("mapMoveMaxJumpSpeed");

    private static bool Prefix(DynamicMap __instance)
    {
        CommanderTacticalMapService? tacticalMap = CommanderTacticalMapService.Instance;
        bool overCommanderUi = CommanderOverlayUi.Instance?.ContainsScreenPoint(Input.mousePosition) == true;
        if (overCommanderUi)
        {
            if (tacticalMap?.IsOpen == true)
            {
                UpdateCameraTracking(__instance);
            }
            return false;
        }

        // The base game's own map waypoint path is kept out of Commander mode (M12-B, O36): its MapControls adds a
        // waypoint chain and writes a destination to every selected icon on a right click, which would compete with
        // the mod's order queue (the destination patch drops the whole queue on a foreign order). Leftover chains
        // are cleared too.
        if (CommanderPlugin.Instance?.IsCommanderModeActive == true)
        {
            if (__instance.waypoints.Count > 0)
            {
                __instance.ClearWaypoints();
            }

            if (Input.GetMouseButtonDown(1) && __instance.selectedIcons.Count > 0)
            {
                // This frame's right click belongs to the Commander order routing instead.
                if (tacticalMap?.IsOpen == true || tacticalMap?.IsFullscreenOpen == true)
                {
                    UpdateCameraTracking(__instance);
                }

                return false;
            }
        }

        if (tacticalMap?.IsOpen != true)
        {
            return true;
        }

        if (__instance.IsCursorInMapRectangle())
        {
            return true;
        }

        UpdateCameraTracking(__instance);
        return false;
    }

    private static void UpdateCameraTracking(DynamicMap map)
    {
        CameraStateManager? camera = SceneSingleton<CameraStateManager>.i;
        if (camera == null)
        {
            return;
        }

        Vector3 cameraPosition = camera.transform.position.ToGlobalPosition().AsVector3() * map.mapDisplayFactor;
        ref Vector2 positionOffset = ref PositionOffset(map);
        ref Vector2 stationaryOffset = ref StationaryOffset(map);
        if (FollowingCamera(map))
        {
            Vector2 target = new(cameraPosition.x, cameraPosition.z);
            Aircraft? aircraft = SceneSingleton<CombatHUD>.i?.aircraft;
            if (aircraft != null && !aircraft.disabled)
            {
                Vector3 forward = aircraft.transform.forward;
                stationaryOffset = target + 5000f * map.mapDisplayFactor * new Vector2(forward.x, forward.z);
            }
            else
            {
                stationaryOffset = Vector2.MoveTowards(stationaryOffset, target, MapMoveMaxJumpSpeed(map));
            }
        }

        map.mapImage.transform.localEulerAngles = Vector3.zero;
        map.mapScaleCenter.transform.localEulerAngles = Vector3.zero;
        Vector2 mapPosition = -stationaryOffset - positionOffset;
        ((RectTransform)map.mapBackground.transform).rect.ClampPos(ref mapPosition, 2f);
        positionOffset = -stationaryOffset - mapPosition;
        map.mapImage.transform.localPosition = mapPosition * map.mapImage.transform.localScale.x;
        map.viewIndicator.transform.localPosition = new Vector3(cameraPosition.x, cameraPosition.z, 0f);
        map.viewIndicator.transform.eulerAngles = new Vector3(
            0f,
            0f,
            map.mapImage.transform.eulerAngles.z - camera.transform.eulerAngles.y);
    }
}

[HarmonyPatch(typeof(DynamicMap), "SelectFromMap")]
internal static class CommanderRallyMapSelectionPatch
{
    private static bool Prefix()
    {
        if (CommanderSpawnService.Instance?.AwaitingRallyPointSelection == true
            || CommanderNavalPurchaseService.Instance?.AwaitingRallySelection == true)
        {
            return false;
        }

        // The Commander owns the selection while the docked tactical map is open (M12-C, O37): the base game's own
        // "click the map selects the nearest icon" path would select behind the mod's selection list and wipe the
        // base icon highlight the mod keeps in sync.
        return CommanderPlugin.Instance?.IsCommanderModeActive != true
            || CommanderTacticalMapService.Instance?.IsOpen != true;
    }
}

/// <summary>
/// The base game's icon click (uGUI) selects through the base map selection; with the docked tactical map open the
/// mod's own left-click handler owns map selection instead (M12-C, O37), so the base path is skipped here to keep
/// one owner of the selection.
/// </summary>
[HarmonyPatch(typeof(UnitMapIcon), nameof(UnitMapIcon.ClickIcon))]
internal static class CommanderMapIconClickPatch
{
    private static bool Prefix()
    {
        return CommanderPlugin.Instance?.IsCommanderModeActive != true
            || CommanderTacticalMapService.Instance?.IsOpen != true;
    }
}

[HarmonyPatch(typeof(DynamicMap), "JumpCameraTo")]
internal static class CommanderDisableBaseMapJumpPatch
{
    private static bool Prefix()
    {
        return CommanderPlugin.Instance?.IsCommanderModeActive != true
            || CommanderTacticalMapService.AllowCommanderMapJump;
    }
}

[HarmonyPatch(typeof(ExtraUiInput), "Update")]
internal static class CommanderKeepTacticalMapOpenPatch
{
    private static bool Prefix()
    {
        if (CommanderPlugin.Instance?.IsCommanderModeActive != true)
        {
            return true;
        }

        if (CommanderTacticalMapService.Instance?.SuppressExtraUiThisFrame == true)
        {
            return false;
        }

        if (!CommanderGameInput.MapDown)
        {
            return true;
        }

        return CommanderTacticalMapService.Instance?.HandleMapKey() != true;
    }
}

[HarmonyPatch(typeof(UnitMapIcon), nameof(UnitMapIcon.UpdateIcon))]
internal static class CommanderTacticalMapIconScalePatch
{
    private static void Postfix(UnitMapIcon __instance)
    {
        if (CommanderPlugin.Instance?.IsCommanderModeActive != true)
        {
            return;
        }

        if (__instance.unit != null && __instance.iconImage != null && __instance.iconImage.sprite == null)
        {
            // Ships (and freshly spawned prefabs) can carry no mapIcon sprite; without one the icon is invisible
            // and unclickable on the map.
            __instance.iconImage.sprite = CommanderGameAccess.GetMapSprite(__instance.unit);
            __instance.iconImage.enabled = true;
        }

        if (__instance.unit != null && CommanderGameAccess.IsCommanderOwned(__instance.unit))
        {
            // Ownership can arrive a few frames after the icon was created (spawn id not assigned yet); force
            // the icon colour to refresh instead of leaving it friendly blue.
            __instance.UpdateColor();
        }

        if (CommanderTacticalMapService.Instance?.IsOpen == true && __instance.iconImage != null)
        {
            __instance.iconImage.transform.localScale *= 1.4f;
        }
    }
}

[HarmonyPatch(typeof(UnitMapIcon), "GetColor")]
internal static class CommanderOwnedMapIconColorPatch
{
    private static readonly System.Reflection.FieldInfo? IsSelectedField = AccessTools.Field(typeof(MapIcon), "isSelected");

    private static void Postfix(UnitMapIcon __instance, ref Color __result)
    {
        Unit? unit = __instance.unit;
        if (unit == null || !CommanderGameAccess.IsCommanderOwned(unit))
        {
            return;
        }

        bool selected = IsSelectedField?.GetValue(__instance) is bool value && value;
        Color owned = selected
            ? CommanderGameAccess.CommanderOwnedSelectedColor
            : CommanderGameAccess.CommanderOwnedColor;
        owned.a = __result.a;
        __result = owned;
    }
}

[HarmonyPatch(typeof(AirbaseMapIcon), nameof(AirbaseMapIcon.ClickIcon))]
internal static class CommanderAirbaseMapClickPatch
{
    private static bool Prefix(AirbaseMapIcon __instance)
    {
        if (CommanderPlugin.Instance?.IsCommanderModeActive != true)
        {
            return true;
        }

        // The compact Tactical Map is for command interaction and should never open
        // the Basegame aircraft-selection panel.
        return CommanderTacticalMapService.Instance?.IsOpen != true;
    }
}
