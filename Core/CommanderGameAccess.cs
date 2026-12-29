using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;
using UnityEngine.UI;

namespace NuclearOptionCommander;

internal static class CommanderGameAccess
{
    private static readonly FieldInfo? UnitMarkerField = AccessTools.Field(typeof(CombatHUD), "unitMarker");
    private static readonly FieldInfo? OnFollowingUnitSetField = AccessTools.Field(typeof(CameraStateManager), "onFollowingUnitSet");
    private static readonly FieldInfo? VehicleDepotSpawnTransformField = AccessTools.Field(typeof(VehicleDepot), "spawnTransform");

    internal static FactionHQ? GetLocalHq()
    {
        return GameManager.GetLocalHQ(out FactionHQ localHq) ? localHq : null;
    }

    internal static FactionHQ? GetPlayerHq()
    {
        return GameManager.GetLocalPlayer<Player>(out Player player) && player != null ? player.HQ : null;
    }

    internal static FactionHQ? GetDynamicMapHq()
    {
        return SceneSingleton<DynamicMap>.i?.HQ;
    }

    internal static FactionHQ? GetSupplyHq()
    {
        FactionHQ? localHq = GetLocalHq();
        if (localHq?.VehicleSupply != null && localHq.VehicleSupply.Count > 0)
        {
            return localHq;
        }

        FactionHQ? dynamicMapHq = GetDynamicMapHq();
        if (dynamicMapHq?.VehicleSupply != null && dynamicMapHq.VehicleSupply.Count > 0)
        {
            return dynamicMapHq;
        }

        FactionHQ? playerHq = GetPlayerHq();
        if (playerHq?.VehicleSupply != null && playerHq.VehicleSupply.Count > 0)
        {
            return playerHq;
        }

        return localHq ?? dynamicMapHq ?? playerHq;
    }

    /// <summary>How close to an icon a map click has to land to pick its unit (pixels; the base game's own is 100).</summary>
    private const float MapIconClickRadiusPixels = 60f;

    private static readonly System.Reflection.FieldInfo? IconLookupField =
        HarmonyLib.AccessTools.Field(typeof(DynamicMap), "iconLookup");

    internal static bool IsFriendlyUnit(Unit? unit, FactionHQ? localHq)
    {
        if (unit == null || localHq == null || unit.disabled)
        {
            return false;
        }

        FactionHQ? unitHq = unit.NetworkHQ;
        return ReferenceEquals(unitHq, localHq) || ReferenceEquals(unit.MapHQ, localHq);
    }

    internal static bool ShouldTrackUnit(Unit? unit, FactionHQ? localHq)
    {
        if (unit == null || unit.disabled || localHq == null)
        {
            return false;
        }

        if (IsFriendlyUnit(unit, localHq))
        {
            return IsCommanderMarkerUnit(unit, localHq);
        }

        if (!IsCommanderMarkerUnit(unit, localHq))
        {
            return false;
        }

        TrackingInfo? tracking = localHq.GetTrackingData(unit.persistentID);
        if (tracking == null)
        {
            return false;
        }

        if (!CommanderSettings.FogOfWarEnabled)
        {
            return Time.timeSinceLevelLoad - tracking.lastSpottedTime <= 8f;
        }

        return Time.timeSinceLevelLoad - tracking.lastSpottedTime <= CommanderSettings.IntelDecaySeconds;
    }

    internal static bool ShouldAllowCommanderSelection(Unit? unit, FactionHQ? localHq)
    {
        if (unit == null || unit.disabled || localHq == null)
        {
            return false;
        }

        if (IsFriendlyUnit(unit, localHq))
        {
            return IsCommanderMarkerUnit(unit, localHq);
        }

        if (!IsCommanderMarkerUnit(unit, localHq))
        {
            return false;
        }

        TrackingInfo? tracking = localHq.GetTrackingData(unit.persistentID);
        if (tracking == null)
        {
            return false;
        }

        if (!CommanderSettings.FogOfWarEnabled)
        {
            return Time.timeSinceLevelLoad - tracking.lastSpottedTime <= 8f;
        }

        return Time.timeSinceLevelLoad - tracking.lastSpottedTime <= CommanderSettings.IntelDecaySeconds;
    }

    internal static bool ShouldRetainCommanderMarker(Unit? unit, FactionHQ? localHq)
    {
        if (unit == null || unit.disabled || localHq == null)
        {
            return false;
        }

        if (IsFriendlyUnit(unit, localHq))
        {
            return true;
        }

        TrackingInfo? tracking = localHq.GetTrackingData(unit.persistentID);
        if (tracking == null)
        {
            return false;
        }

        if (!CommanderSettings.FogOfWarEnabled)
        {
            return Time.timeSinceLevelLoad - tracking.lastSpottedTime <= 8f;
        }

        return Time.timeSinceLevelLoad - tracking.lastSpottedTime <= CommanderSettings.IntelDecaySeconds;
    }

    private static bool IsCommanderMarkerUnit(Unit unit, FactionHQ localHq)
    {
        // Aircraft are deliberately absent: the Commander sees them through the base game's own intel and
        // markers, but has no command path for them (D17).
        if (unit is GroundVehicle || unit is Ship || unit is Missile)
        {
            return true;
        }

        if (HasFriendlyDepot(unit, localHq))
        {
            return true;
        }

        if (unit is not Building)
        {
            return false;
        }

        if (unit.GetComponent<Factory>() != null)
        {
            // M11-R: a factory is only clickable while the Commander controls it - pausing his own factory is the
            // one thing to do with it, and a mission factory can only be tasked when it is selected too (D7, D10).
            return IsCommanderControlledFactory(unit);
        }

        return unit.weaponStations.Count > 0
            || unit.GetComponentInChildren<Rearmer>(true) != null;
    }

    /// <summary>
    /// True when the building is a factory under Commander control: one he built or a mission factory he tasked
    /// (<see cref="CommanderProductionService"/>). Read from the synced <see cref="CommanderState.Factories"/> list
    /// so a client selects the same factories as the host; a factory that is neither (a mission factory nobody
    /// tasked, an enemy one) stays unselectable and unmarked.
    /// </summary>
    internal static bool IsCommanderControlledFactory(Unit? unit)
    {
        if (unit == null || unit.disabled || unit.persistentID.Id == 0u || unit.GetComponent<Factory>() == null)
        {
            return false;
        }

        CommanderState? state = CommanderStateService.LocalState;
        if (state == null)
        {
            return false;
        }

        uint factoryId = unit.persistentID.Id;
        for (int i = 0; i < state.Factories.Count; i++)
        {
            if (state.Factories[i].FactoryId == factoryId)
            {
                return true;
            }
        }

        return false;
    }

    internal static bool HasFriendlyDepot(Unit? unit, FactionHQ? localHq)
    {
        return GetFriendlyDepotFromUnit(unit, localHq) != null;
    }

    internal static Transform? GetMarkerParent()
    {
        GameplayUI? gameplayUi = SceneSingleton<GameplayUI>.i;
        if (gameplayUi?.gameplayCanvas != null)
        {
            return gameplayUi.gameplayCanvas.transform;
        }

        return gameplayUi != null ? gameplayUi.transform : null;
    }

    internal static Image? CreateMarkerImage(Transform parent)
    {
        CombatHUD? combatHud = SceneSingleton<CombatHUD>.i;
        GameObject? prefab = combatHud != null ? UnitMarkerField?.GetValue(combatHud) as GameObject : null;
        GameObject markerObject;

        if (prefab != null)
        {
            markerObject = Object.Instantiate(prefab, parent);
        }
        else
        {
            markerObject = new GameObject("CommanderMarker", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            markerObject.transform.SetParent(parent, false);
        }

        Image? image = markerObject.GetComponent<Image>();
        RectTransform? rectTransform = markerObject.transform as RectTransform;
        if (image == null || rectTransform == null)
        {
            Object.Destroy(markerObject);
            return null;
        }

        rectTransform.SetParent(parent, false);
        rectTransform.anchorMin = Vector2.zero;
        rectTransform.anchorMax = Vector2.zero;
        rectTransform.pivot = new Vector2(0.5f, 0.5f);
        image.raycastTarget = false;
        image.enabled = false;
        return image;
    }

    internal static Sprite? GetFriendlySprite(Unit unit)
    {
        if (unit.definition is ShipDefinition ship)
        {
            EnsureShipPresentation(ship);
        }

        return unit.definition != null && unit.definition.friendlyIcon != null
            ? unit.definition.friendlyIcon
            : GameAssets.i != null
                ? GameAssets.i.targetUnitSpriteFriendly
                : null;
    }

    internal static Sprite? GetHostileSprite(Unit unit)
    {
        if (unit.definition is ShipDefinition ship)
        {
            EnsureShipPresentation(ship);
        }

        return unit.definition != null && unit.definition.hostileIcon != null
            ? unit.definition.hostileIcon
            : GameAssets.i != null
                ? GameAssets.i.targetUnitSprite
                : null;
    }

    internal static Color GetFriendlyColor()
    {
        return GameAssets.i != null ? GameAssets.i.HUDFriendly : Color.green;
    }

    internal static Color GetSelectedFriendlyColor()
    {
        return GameAssets.i != null ? GameAssets.i.HUDFriendlySelected : Color.cyan;
    }

    internal static Color GetHostileColor()
    {
        return GameAssets.i != null ? GameAssets.i.HUDHostile : Color.red;
    }

    /// <summary>Commander-owned units and buildings read purple on the map and world markers instead of friendly blue.</summary>
    internal static readonly Color CommanderOwnedColor = new(0.72f, 0.34f, 0.96f, 1f);
    internal static readonly Color CommanderOwnedSelectedColor = new(0.88f, 0.66f, 1f, 1f);

    /// <summary>
    /// True when this unit or building is in the Commander's synced ownership lists (D25). Works on a client too,
    /// because the lists travel in the snapshot; the server-side registry is the authoritative source on the host.
    /// </summary>
    internal static bool IsCommanderOwned(Unit? unit)
    {
        if (unit == null)
        {
            return false;
        }

        if (CommanderOwnershipService.IsPendingOwned(unit))
        {
            return true;
        }

        if (unit.disabled || unit.persistentID.Id == 0u)
        {
            return false;
        }

        uint unitId = unit.persistentID.Id;

        if (CommanderOwnershipService.TryGetOwner(unitId, out _)
            || CommanderOwnershipService.TryGetBuildingOwner(unitId, out _))
        {
            return true;
        }

        CommanderState? state = CommanderStateService.LocalState;
        if (state == null)
        {
            return false;
        }

        for (int i = 0; i < state.OwnedUnits.Count; i++)
        {
            if (state.OwnedUnits[i].UnitId == unitId)
            {
                return true;
            }
        }

        for (int i = 0; i < state.OwnedBuildings.Count; i++)
        {
            if (state.OwnedBuildings[i].BuildingId == unitId)
            {
                return true;
            }
        }

        return false;
    }

    internal static Color GetSelectedHostileColor()
    {
        return GameAssets.i != null ? GameAssets.i.HUDHostileSelected : new Color(1f, 0.45f, 0.25f);
    }

    internal static float GetBaseScale(Unit unit)
    {
        float iconSize = unit.definition != null && unit.definition.iconSize > 0f ? unit.definition.iconSize : 1f;
        float userScale = PlayerSettings.hmdIconSize > 0f ? PlayerSettings.hmdIconSize : 1f;
        return iconSize * userScale;
    }

    internal static bool TryGetWorldMarkerState(Unit unit, Camera camera, out Vector3 screenPosition, out float scale)
    {
        return TryGetWorldMarkerState(unit.GlobalPosition(), camera, out screenPosition, out scale);
    }

    internal static bool TryGetWorldMarkerState(GlobalPosition unitPosition, Camera camera, out Vector3 screenPosition, out float scale)
    {
        screenPosition = default;
        scale = 1f;
        Vector3 worldPosition = GlobalPositionExtensions.ToLocalPosition(unitPosition);
        Vector3 cameraPosition = camera.transform.position;
        Vector3 direction = worldPosition - cameraPosition;
        if (Vector3.Dot(direction, camera.transform.forward) <= 0f)
        {
            return false;
        }

        Vector3 worldToScreen = camera.WorldToScreenPoint(worldPosition);
        if (worldToScreen.z <= 0f)
        {
            return false;
        }

        if (worldToScreen.x < 0f || worldToScreen.x > Screen.width || worldToScreen.y < 0f || worldToScreen.y > Screen.height)
        {
            return false;
        }

        float distance = Vector3.Distance(cameraPosition, worldPosition);
        float distanceFactor = Mathf.Clamp01(distance * 0.00004f - 0.5f);
        scale = Mathf.Lerp(1f, 0.45f, distanceFactor);
        screenPosition = new Vector3(worldToScreen.x, worldToScreen.y, 0f);
        return true;
    }

    /// <summary>
    /// The unit under a screen point when it is hostile to <paramref name="hq"/> (M11-C, O6): the right-click attack
    /// target. Sorted by distance like the selection raycast, so the nearest enemy is the one picked.
    /// </summary>
    internal static bool TryRaycastHostileUnit(Vector2 screenPosition, FactionHQ? hq, out Unit unit)
    {
        unit = null!;

        Camera? camera = SceneSingleton<CameraStateManager>.i?.mainCamera;
        if (camera == null || hq == null)
        {
            return false;
        }

        Ray ray = camera.ScreenPointToRay(screenPosition);
        RaycastHit[] hits = Physics.RaycastAll(ray, 500000f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        if (hits.Length == 0)
        {
            return false;
        }

        System.Array.Sort(hits, static (a, b) => a.distance.CompareTo(b.distance));
        for (int i = 0; i < hits.Length; i++)
        {
            Unit? hitUnit = hits[i].collider.GetComponentInParent<Unit>();
            if (hitUnit == null)
            {
                hitUnit = hits[i].collider.GetComponentInParent<UnitPart>()?.parentUnit;
            }

            if (hitUnit == null || hitUnit.disabled || IsFriendlyUnit(hitUnit, hq))
            {
                continue;
            }

            unit = hitUnit;
            return true;
        }

        return false;
    }

    /// <summary>
    /// The friendly unit (including a trailer or container) under a screen point, used by the LOAD order pick and
    /// the direct right-click load (M17, O51). Any friendly unit counts; the caller filters by class.
    /// </summary>
    internal static bool TryRaycastFriendlyUnit(Vector2 screenPosition, FactionHQ? hq, out Unit unit)
    {
        unit = null!;
        Camera? camera = SceneSingleton<CameraStateManager>.i?.mainCamera;
        if (camera == null || hq == null)
        {
            return false;
        }

        Ray ray = camera.ScreenPointToRay(screenPosition);
        RaycastHit[] hits = Physics.RaycastAll(ray, 500000f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        if (hits.Length == 0)
        {
            return false;
        }

        System.Array.Sort(hits, static (a, b) => a.distance.CompareTo(b.distance));
        for (int i = 0; i < hits.Length; i++)
        {
            Unit? hitUnit = hits[i].collider.GetComponentInParent<Unit>();
            if (hitUnit == null)
            {
                hitUnit = hits[i].collider.GetComponentInParent<UnitPart>()?.parentUnit;
            }

            if (hitUnit == null || hitUnit.disabled || !IsFriendlyUnit(hitUnit, hq))
            {
                continue;
            }

            unit = hitUnit;
            return true;
        }

        return false;
    }

    /// <summary>
    /// The damaged friendly structure under a screen point (M11-V, right-click a builder on a friendly unit): the
    /// nearest collider whose unit is friendly to <paramref name="hq"/>, is something the base game can repair
    /// (<see cref="IRepairable"/>) and is damaged by the mod's own part-health test
    /// (<see cref="CommanderRepairOrderService.IsDamagedStructure"/>) - so a building that still stands but whose
    /// prefab never flagged itself repairable counts too. Independent of the selection rules, so any friendly
    /// building can be ordered repaired, not only the ones the Commander may select.
    /// </summary>
    internal static bool TryRaycastFriendlyRepairable(Vector2 screenPosition, FactionHQ? hq, out Unit unit)
    {
        unit = null!;

        Camera? camera = SceneSingleton<CameraStateManager>.i?.mainCamera;
        if (camera == null || hq == null)
        {
            return false;
        }

        Ray ray = camera.ScreenPointToRay(screenPosition);
        RaycastHit[] hits = Physics.RaycastAll(ray, 500000f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        if (hits.Length == 0)
        {
            return false;
        }

        System.Array.Sort(hits, static (a, b) => a.distance.CompareTo(b.distance));
        for (int i = 0; i < hits.Length; i++)
        {
            Unit? hitUnit = hits[i].collider.GetComponentInParent<Unit>();
            if (hitUnit == null)
            {
                hitUnit = hits[i].collider.GetComponentInParent<UnitPart>()?.parentUnit;
            }

            if (hitUnit == null
                || hitUnit.disabled
                || !IsFriendlyUnit(hitUnit, hq)
                || !CommanderRepairOrderService.IsDamagedStructure(hitUnit))
            {
                continue;
            }

            unit = hitUnit;
            return true;
        }

        return false;
    }

    internal static bool TryRaycastSelectableUnit(Vector2 screenPosition, out Unit unit)
    {
        unit = null!;

        Camera? camera = SceneSingleton<CameraStateManager>.i?.mainCamera;
        if (camera == null)
        {
            return false;
        }

        Ray ray = camera.ScreenPointToRay(screenPosition);
        RaycastHit[] hits = Physics.RaycastAll(ray, 500000f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        if (hits.Length == 0)
        {
            return false;
        }

        System.Array.Sort(hits, static (a, b) => a.distance.CompareTo(b.distance));
        FactionHQ? localHq = GetLocalHq();
        for (int i = 0; i < hits.Length; i++)
        {
            VehicleDepot? hitDepot = hits[i].collider.GetComponentInParent<VehicleDepot>();
            if (hitDepot != null)
            {
                Unit? depotOwner = GetDepotOwner(hitDepot);
                if (ShouldAllowCommanderSelection(depotOwner, localHq))
                {
                    unit = depotOwner!;
                    return true;
                }
            }

            Unit? hitUnit = hits[i].collider.GetComponentInParent<Unit>();
            if (hitUnit == null)
            {
                hitUnit = hits[i].collider.GetComponentInParent<UnitPart>()?.parentUnit;
            }
            if (ShouldAllowCommanderSelection(hitUnit, localHq))
            {
                unit = hitUnit!;
                return true;
            }
        }

        return false;
    }

    internal static bool TryRaycastWorldPosition(Vector2 screenPosition, out GlobalPosition position)
    {
        position = default;
        Camera? camera = SceneSingleton<CameraStateManager>.i?.mainCamera;
        if (camera == null)
        {
            return false;
        }

        Ray ray = camera.ScreenPointToRay(screenPosition);
        if (!Physics.Raycast(ray, out RaycastHit hit, 500000f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            return false;
        }

        position = GlobalPositionExtensions.ToGlobalPosition(hit.point);
        return true;
    }

    /// <summary>
    /// The order landing point under the screen position (M12-B, O36): the projected map point when the cursor is on
    /// a map (the docked tactical map or the fullscreen one), otherwise the ground point under the 3D cursor. Every
    /// order target confirm reads this, so a picked order can be pointed at the map exactly like at the world.
    /// </summary>
    internal static bool TryResolveOrderPoint(Vector2 screenPosition, out GlobalPosition position)
    {
        CommanderTacticalMapService? map = CommanderTacticalMapService.Instance;
        if (map != null && map.TryGetMapCursorPoint(screenPosition, out position))
        {
            return true;
        }

        return TryRaycastWorldPosition(screenPosition, out position);
    }

    /// <summary>
    /// The hostile unit whose map icon sits under the map cursor, if any (M12-B, O36): a right click on an enemy icon
    /// on the map is an attack order, like a right click on the enemy in the world (M11-C). The icons are compared by
    /// their on-screen position like the base game's own map selection does, nearest first, and only visible icons of
    /// units hostile to <paramref name="hq"/> count.
    /// </summary>
    internal static bool TryGetHostileAtMapCursor(Vector2 screenPosition, FactionHQ? hq, out Unit unit)
    {
        unit = null!;
        DynamicMap? dynamicMap = SceneSingleton<DynamicMap>.i;
        if (dynamicMap == null || hq == null || IconLookupField?.GetValue(dynamicMap) is not System.Collections.IEnumerable icons)
        {
            return false;
        }

        float bestDistance = MapIconClickRadiusPixels * MapIconClickRadiusPixels;
        foreach (object? entry in icons)
        {
            if (entry is not System.Collections.Generic.KeyValuePair<Unit, UnitMapIcon> pair)
            {
                continue;
            }

            UnitMapIcon? icon = pair.Value;
            Unit? candidate = pair.Key;
            if (icon == null || candidate == null || candidate.disabled || !icon.iconImage.enabled)
            {
                continue;
            }

            if (IsFriendlyUnit(candidate, hq))
            {
                continue;
            }

            Vector3 iconPosition = icon.transform.position;
            float dx = iconPosition.x - screenPosition.x;
            float dy = iconPosition.y - screenPosition.y;
            float squareDistance = dx * dx + dy * dy;
            if (squareDistance <= bestDistance)
            {
                bestDistance = squareDistance;
                unit = candidate;
            }
        }

        return unit != null;
    }

    /// <summary>
    /// The wreckage under a screen point (M13, D51, right-click a builder on a wreck): the nearest collider that
    /// belongs to a base-game <see cref="Wreckage"/> object. Scenery, buildings and units are not wrecks, so only a
    /// real wreck can be recycled.
    /// </summary>
    internal static bool TryRaycastWreck(Vector2 screenPosition, out Wreckage wreck)
    {
        wreck = null!;

        Camera? camera = SceneSingleton<CameraStateManager>.i?.mainCamera;
        if (camera == null)
        {
            return false;
        }

        Ray ray = camera.ScreenPointToRay(screenPosition);
        RaycastHit[] hits = Physics.RaycastAll(ray, 500000f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        if (hits.Length == 0)
        {
            return false;
        }

        System.Array.Sort(hits, static (a, b) => a.distance.CompareTo(b.distance));
        for (int i = 0; i < hits.Length; i++)
        {
            Wreckage? hitWreck = hits[i].collider.GetComponentInParent<Wreckage>();
            if (hitWreck != null)
            {
                wreck = hitWreck;
                return true;
            }
        }

        return false;
    }

    internal static bool TryRaycastWaterPosition(Vector2 screenPosition, out GlobalPosition position)
    {
        position = default;
        Camera? camera = SceneSingleton<CameraStateManager>.i?.mainCamera;
        if (camera == null)
        {
            return false;
        }

        Ray ray = camera.ScreenPointToRay(screenPosition);
        if (!Datum.WaterPlane().Raycast(ray, out float distance) || distance < 0f || distance > 500000f)
        {
            return false;
        }

        position = GlobalPositionExtensions.ToGlobalPosition(ray.GetPoint(distance));
        return true;
    }

    internal static bool ShouldAllowCommanderMove(Unit? unit)
    {
        return ShouldAllowCommanderMove(unit, GetLocalHq());
    }

    /// <summary>
    /// The same test against an explicit faction: the server-side services (order queue, build orders) act for the
    /// faction that sent the order, not for the machine's own player, so they must not read the local HQ.
    /// </summary>
    internal static bool ShouldAllowCommanderMove(Unit? unit, FactionHQ? hq)
    {
        // A hauler the towing service is driving (a paired spawn carry, a RELOCATE) is still the player's unit: a
        // player order takes it over and the haul is released (M15 revision, owner report: the spawned tractor could
        // not be ordered anywhere).
        return IsFriendlyUnit(unit, hq)
            && (unit is GroundVehicle || unit is Ship);
    }

    internal static bool IsFriendlyDepot(VehicleDepot? depot)
    {
        return IsFriendlyDepot(depot, GetLocalHq());
    }

    internal static bool IsFriendlyDepot(VehicleDepot? depot, FactionHQ? localHq)
    {
        return depot != null && IsFriendlyUnit(GetDepotOwner(depot), localHq);
    }

    internal static Unit? GetDepotOwner(VehicleDepot? depot)
    {
        if (depot == null)
        {
            return null;
        }

        return depot.attachedUnit != null ? depot.attachedUnit : depot.GetComponentInParent<Unit>();
    }

    internal static VehicleDepot? GetFriendlyDepotFromUnit(Unit? unit, FactionHQ? localHq)
    {
        if (unit == null)
        {
            return null;
        }

        VehicleDepot? childDepot = unit.GetComponentInChildren<VehicleDepot>();
        return IsFriendlyDepot(childDepot, localHq) ? childDepot : null;
    }

    internal static UnitCommand? GetUnitCommand(Unit unit)
    {
        return unit switch
        {
            GroundVehicle groundVehicle => groundVehicle.UnitCommand,
            Ship ship => ship.UnitCommand,
            _ => null
        };
    }

    internal static bool SetUnitHoldPosition(Unit unit, bool hold)
    {
        switch (unit)
        {
            case GroundVehicle groundVehicle:
                groundVehicle.SetHoldPosition(hold);
                return true;
            case Ship ship:
                ship.SetHoldPosition(hold);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// True while the unit is engaging something: one of its weapon stations reports a live target
    /// (<c>WeaponStation.GetStationTarget()</c>), or the base game's own <c>Unit.RecentlyFired</c> window says it
    /// fired in the last few seconds. The order queue reads this to pause an attack-move instead of driving past a
    /// contact (M11-F, owner report: "the tanks are clearly engaging an enemy but are not stopping").
    /// </summary>
    internal static bool IsEngaging(Unit? unit)
    {
        if (unit == null || unit.disabled)
        {
            return false;
        }

        List<WeaponStation>? stations = unit.weaponStations;
        if (stations != null)
        {
            for (int i = 0; i < stations.Count; i++)
            {
                WeaponStation station = stations[i];
                if (station == null)
                {
                    continue;
                }

                Unit target = station.GetStationTarget();
                if (target != null && !target.disabled)
                {
                    return true;
                }
            }
        }

        return unit.RecentlyFired;
    }

    internal static bool TryGetCurrentCommandPosition(Unit unit, out GlobalPosition position)
    {
        position = default;
        UnitCommand? unitCommand = GetUnitCommand(unit);
        if (unitCommand == null)
        {
            return false;
        }

        UnitCommand.Command command = unitCommand.GetCommandCached();
        position = command.position;
        return command.time > 0f || command.player != null || !command.position.Equals(default(GlobalPosition));
    }

    internal static bool TrySetDestination(Unit unit, GlobalPosition destination)
    {
        UnitCommand? unitCommand = GetUnitCommand(unit);
        if (unitCommand == null)
        {
            return false;
        }

        unitCommand.SetDestination(destination, true);
        return true;
    }

    internal static Transform? GetDepotSpawnTransform(VehicleDepot depot)
    {
        return VehicleDepotSpawnTransformField?.GetValue(depot) as Transform;
    }

    internal static Vector3 GetDepotSpawnPosition(VehicleDepot depot)
    {
        Transform? spawnTransform = GetDepotSpawnTransform(depot);
        return spawnTransform != null ? spawnTransform.position : depot.transform.position;
    }

    /// <summary>
    /// A point out in front of the depot gate, <paramref name="offsetMeters"/> along the depot's own exit rail.
    /// The base game pushes a freshly spawned vehicle along <c>spawnTransform.forward</c> and calls it clear of the
    /// depot past 25 m (<c>VehicleDepot.MoveVehicleFromDepot</c>), so the same direction is the apron a unit
    /// should drive to instead of trying to fit inside the building.
    /// </summary>
    internal static Vector3 GetDepotGatePosition(VehicleDepot depot, float offsetMeters)
    {
        Transform? spawnTransform = GetDepotSpawnTransform(depot);
        if (spawnTransform == null)
        {
            return depot.transform.position;
        }

        Vector3 forward = spawnTransform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.01f)
        {
            return spawnTransform.position;
        }

        return spawnTransform.position + forward.normalized * offsetMeters;
    }

    internal static float HorizontalDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f;
        b.y = 0f;
        return Vector3.Distance(a, b);
    }

    internal static bool ApproximatelyEqual(GlobalPosition a, GlobalPosition b, float toleranceMeters)
    {
        return HorizontalDistance(a.AsVector3(), b.AsVector3()) <= toleranceMeters;
    }

    internal static bool IsSpawnableVehicleDefinition(VehicleDefinition? definition)
    {
        if (definition?.unitPrefab == null)
        {
            return false;
        }

        return definition.unitPrefab.GetComponent<GroundVehicle>() != null;
    }


    internal static void CollectFactionVehicleDefinitions(List<VehicleDefinition> buffer)
    {
        buffer.Clear();
        FactionHQ? hq = GetSupplyHq();
        if (hq?.faction == null)
        {
            return;
        }

        List<Faction.ConvoyGroup> convoyGroups = hq.faction.GetConvoyGroups();
        for (int groupIndex = 0; groupIndex < convoyGroups.Count; groupIndex++)
        {
            List<Faction.ConvoyUnit> constituents = convoyGroups[groupIndex].Constituents;
            for (int unitIndex = 0; unitIndex < constituents.Count; unitIndex++)
            {
                if (constituents[unitIndex].Type is VehicleDefinition definition
                    && IsSpawnableVehicleDefinition(definition)
                    && !buffer.Contains(definition))
                {
                    buffer.Add(definition);
                }
            }
        }
    }

    internal static string GetUnitLabel(Unit? unit)
    {
        if (unit == null)
        {
            return "Unknown unit";
        }

        if (!string.IsNullOrWhiteSpace(unit.UniqueName))
        {
            return unit.UniqueName;
        }

        if (!string.IsNullOrWhiteSpace(unit.unitName))
        {
            return unit.unitName;
        }

        return unit.name;
    }

    /// <summary>
    /// The stable key the game itself looks a definition up by (<c>Encyclopedia.Lookup</c> is keyed by
    /// <c>IHasJsonKey.JsonKey</c>). Used for everything that crosses the wire or is stored, never the display name.
    /// </summary>
    internal static string GetDefinitionKey(UnitDefinition? definition)
    {
        if (definition == null)
        {
            return string.Empty;
        }

        string key = ((IHasJsonKey)definition).JsonKey;
        return string.IsNullOrEmpty(key) ? definition.name : key;
    }

    /// <summary>Vehicle definitions by key; built once per session (see <see cref="TryResolveVehicleDefinition"/>).</summary>
    private static readonly Dictionary<string, VehicleDefinition> VehicleDefinitionByKey = new(System.StringComparer.Ordinal);
    private static bool vehicleDefinitionCacheBuilt;

    /// <summary>
    /// Resolves a <see cref="VehicleDefinition"/> by its key. The lookup runs every frame from the HUD, so the
    /// definitions are scanned once per session and cached: <c>Resources.FindObjectsOfTypeAll</c> is a full asset
    /// scan and was the cause of the placement-time slowdown.
    /// </summary>
    internal static bool TryResolveVehicleDefinition(string? key, out VehicleDefinition definition)
    {
        definition = null!;
        if (string.IsNullOrEmpty(key))
        {
            return false;
        }

        if (!vehicleDefinitionCacheBuilt)
        {
            vehicleDefinitionCacheBuilt = true;
            VehicleDefinitionByKey.Clear();
            VehicleDefinition[] definitions = Resources.FindObjectsOfTypeAll<VehicleDefinition>();
            for (int i = 0; i < definitions.Length; i++)
            {
                VehicleDefinition candidate = definitions[i];
                if (candidate == null)
                {
                    continue;
                }

                string candidateKey = GetDefinitionKey(candidate);
                if (candidateKey.Length > 0 && !VehicleDefinitionByKey.ContainsKey(candidateKey))
                {
                    VehicleDefinitionByKey[candidateKey] = candidate;
                }
            }
        }

        return VehicleDefinitionByKey.TryGetValue(key!, out definition!);
    }

    /// <summary>Drops the cached definition lookups (called when the scene changes).</summary>
    internal static void ResetDefinitionCache()
    {
        VehicleDefinitionByKey.Clear();
        vehicleDefinitionCacheBuilt = false;
        ShipDefinitionByKey.Clear();
        shipDefinitionCacheBuilt = false;
    }

    private static readonly Dictionary<string, ShipDefinition> ShipDefinitionByKey = new(System.StringComparer.Ordinal);
    private static bool shipDefinitionCacheBuilt;

    /// <summary>Resolves a ship definition by its key (naval production, M7). Cached like the vehicle lookup.</summary>
    internal static bool TryResolveShipDefinition(string? key, out ShipDefinition definition)
    {
        definition = null!;
        if (string.IsNullOrEmpty(key))
        {
            return false;
        }

        if (!shipDefinitionCacheBuilt)
        {
            shipDefinitionCacheBuilt = true;
            ShipDefinitionByKey.Clear();
            Encyclopedia? encyclopedia = Encyclopedia.i;
            if (encyclopedia?.ships != null)
            {
                for (int i = 0; i < encyclopedia.ships.Count; i++)
                {
                    ShipDefinition candidate = encyclopedia.ships[i];
                    if (candidate == null || !IsSpawnableShipDefinition(candidate))
                    {
                        continue;
                    }

                    string candidateKey = GetDefinitionKey(candidate);
                    if (candidateKey.Length > 0 && !ShipDefinitionByKey.ContainsKey(candidateKey))
                    {
                        ShipDefinitionByKey[candidateKey] = candidate;
                    }
                }
            }
        }

        if (ShipDefinitionByKey.TryGetValue(key!, out definition!))
        {
            EnsureShipPresentation(definition);
            return true;
        }

        definition = null!;
        return false;
    }

    /// <summary>
    /// Ship definitions ship without a map icon size in some builds, which makes DynamicMap skip their map icon
    /// entirely (invisible and unclickable on the map). Give them a usable size and fallback icon sprites.
    /// </summary>
    internal static void EnsureShipPresentation(ShipDefinition? definition)
    {
        if (definition == null)
        {
            return;
        }

        if (definition.mapIconSize <= 0f)
        {
            definition.mapIconSize = 1f;
        }

        if (definition.iconSize <= 0f)
        {
            definition.iconSize = 1f;
        }

        if (definition.friendlyIcon == null && GameAssets.i != null)
        {
            definition.friendlyIcon = GameAssets.i.targetUnitSpriteFriendly ?? GameAssets.i.minimizedFriendlySprite;
        }

        if (definition.hostileIcon == null && GameAssets.i != null)
        {
            definition.hostileIcon = GameAssets.i.targetUnitSprite ?? GameAssets.i.minimizedHostileSprite;
        }

        if (definition.mapIcon == null)
        {
            definition.mapIcon = definition.friendlyIcon
                ?? (GameAssets.i != null ? GameAssets.i.targetUnitSpriteFriendly ?? GameAssets.i.minimizedFriendlySprite : null);
        }
    }

    internal static Sprite? GetMapSprite(Unit? unit)
    {
        if (unit?.definition == null)
        {
            return GameAssets.i != null ? GameAssets.i.targetUnitSpriteFriendly ?? GameAssets.i.minimizedFriendlySprite : null;
        }

        UnitDefinition definition = unit.definition;
        if (definition is ShipDefinition ship)
        {
            EnsureShipPresentation(ship);
        }

        if (definition.mapIcon != null)
        {
            return definition.mapIcon;
        }

        bool friendly = IsFriendlyUnit(unit, GetLocalHq());
        if (friendly)
        {
            return definition.friendlyIcon
                ?? (GameAssets.i != null ? GameAssets.i.targetUnitSpriteFriendly ?? GameAssets.i.minimizedFriendlySprite : null);
        }

        return definition.hostileIcon
            ?? (GameAssets.i != null ? GameAssets.i.targetUnitSprite ?? GameAssets.i.minimizedHostileSprite : null);
    }

    internal static bool IsSpawnableShipDefinition(ShipDefinition? definition)
    {
        return definition != null
            && definition.unitPrefab != null
            && definition.unitPrefab.GetComponent<Ship>() != null
            && definition.IsAllowed(includeEventContent: false);
    }

    /// <summary>Ground vehicle or ship: anything the Commander's factories may produce (D7, D26, M7).</summary>
    internal static bool TryResolveProducibleDefinition(string? key, out UnitDefinition definition)
    {
        if (TryResolveVehicleDefinition(key, out VehicleDefinition vehicle))
        {
            definition = vehicle;
            return true;
        }

        if (TryResolveShipDefinition(key, out ShipDefinition ship))
        {
            definition = ship;
            return true;
        }

        definition = null!;
        return false;
    }

    /// <summary>
    /// The display name of a unit definition key (M13): resolved through the producible-definition lookup, so a
    /// wreck's remembered key can be named. The key itself is the fallback.
    /// </summary>
    internal static string GetDefinitionLabel(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return "wreck";
        }

        return TryResolveProducibleDefinition(key, out UnitDefinition definition)
            ? GetUnitDefinitionLabel(definition)
            : key!;
    }

    internal static string GetUnitDefinitionLabel(UnitDefinition? definition)
    {
        if (definition == null)
        {
            return "Unknown unit";
        }

        if (!string.IsNullOrWhiteSpace(definition.unitName))
        {
            return definition.unitName;
        }

        if (!string.IsNullOrWhiteSpace(definition.code))
        {
            return definition.code;
        }

        return GetDefinitionKey(definition);
    }

    internal static string GetVehicleLabel(VehicleDefinition? definition)
    {
        if (definition == null)
        {
            return "Unknown vehicle";
        }

        if (!string.IsNullOrWhiteSpace(definition.unitName))
        {
            return definition.unitName;
        }

        if (!string.IsNullOrWhiteSpace(definition.code))
        {
            return definition.code;
        }

        return definition.name;
    }

    internal static string GetVehicleCategoryLabel(VehicleDefinition? definition)
    {
        if (definition == null)
        {
            return "Other";
        }

        if (IsUncrewedGroundVehicleDefinition(definition))
        {
            return "UGV";
        }

        // M15 (D53): the editable class lists decide the two payload classes; the manpower heuristic is kept only
        // for the plain "Trailer" label of a unit the lists do not name.
        CommanderUnitClass unitClass = CommanderUnitClassCatalog.Classify(definition);
        if (unitClass == CommanderUnitClass.Trailer)
        {
            return "Trailer";
        }

        if (unitClass == CommanderUnitClass.Container)
        {
            return "Container";
        }

        if (IsTrailerVehicleDefinition(definition))
        {
            return "Trailer";
        }

        return definition.vehicleType switch
        {
            VehicleType.TRUCK => "Truck",
            VehicleType.UGV => "UGV",
            VehicleType.LCV => "Light Vehicle",
            VehicleType.AFV => "AFV",
            VehicleType.MBT => "MBT",
            VehicleType.ART => "Artillery",
            VehicleType.AAA => "AAA",
            VehicleType.IR_SAM => "IR SAM",
            VehicleType.R_SAM => "Radar SAM",
            VehicleType.RDR => "Radar",
            _ => "Other",
        };
    }

    internal static bool IsTrailerVehicleDefinition(VehicleDefinition? definition)
    {
        return definition != null
            && definition.manpower == 0
            && !IsUncrewedGroundVehicleDefinition(definition);
    }

    private static bool IsUncrewedGroundVehicleDefinition(VehicleDefinition definition)
    {
        return definition.vehicleType == VehicleType.UGV
            || (!string.IsNullOrWhiteSpace(definition.code)
                && definition.code.StartsWith("UGV", System.StringComparison.OrdinalIgnoreCase));
    }

    internal static void RaiseFollowingUnitSet(Unit? unit)
    {
        if (OnFollowingUnitSetField == null)
        {
            return;
        }

        object? eventOwner = OnFollowingUnitSetField.IsStatic ? null : SceneSingleton<CameraStateManager>.i;
        object? eventValue = OnFollowingUnitSetField.GetValue(eventOwner);
        if (eventValue is System.Action<Unit> legacyCallback)
        {
            legacyCallback(unit!);
            return;
        }

        // 0.35.4 changed CameraStateManager.onFollowingUnitSet from a C# event to
        // NuclearOption.SafeEvent<Unit>. Raise it through SafeEvent<T>.Invoke.
        if (eventValue == null)
        {
            return;
        }

        MethodInfo? invokeMethod = eventValue.GetType().GetMethod(
            "Invoke",
            new[] { typeof(Unit) });
        invokeMethod?.Invoke(eventValue, new object?[] { unit });
    }
}
