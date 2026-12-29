using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Building a factory or an earthwork (D11, D15): the Commander pays the cost up front, a builder drives to the
/// site and constructs it over a build time proportional to that cost (M9). The building is a real
/// <see cref="Building"/> spawned through the base game's own <c>Spawner.SpawnBuilding</c>, so it is destructible,
/// repairable, counted and visible exactly like a mission-placed building (D11). It is registered as
/// Commander-owned (D25 building cap); a factory also starts producing its one product (D7) into the Commander
/// reserve (M5), while an emplacement is a static structure with no product.
/// Server only.
/// </summary>
internal static class CommanderConstructionService
{
    private const float MinimumGroundNormalY = 0.93f;
    private const float SpacingMarginMeters = 25f;
    private const float ExtraBuildingSpacingMeters = 20f;

    /// <summary>Fallback footprint used when a building definition has no usable size (same numbers the ghost uses).</summary>
    private const float FallbackFootprintLength = 60f;
    private const float FallbackFootprintWidth = 40f;
    private const float MinimumFootprintAxis = 12f;
    private const float MinimumStructureFootprintAxis = 6f;

    /// <summary>How far outside the outline the placement ghost's FRONT/EXIT arrow tip sits (M11-P, O22).</summary>
    private const float FrontMarkerStandoffMeters = 6f;

    /// <summary>Bounds on the per-builder speed factor, so a mis-read prefab rate cannot stall or finish a build at once.</summary>
    private const float MinimumBuildSpeedFactor = 0.1f;
    private const float MaximumBuildSpeedFactor = 10f;

    /// <summary><c>Repairer.repairRate</c> is private in the game assembly; it is the D28 build-speed input.</summary>
    private static readonly FieldInfo? RepairRateField = AccessTools.Field(typeof(Repairer), "repairRate");

    /// <summary>Seconds a builder takes to raise a building of this cost; proportional to cash with a floor.</summary>
    internal static float GetBuildSeconds(float cost)
    {
        float seconds = Mathf.Max(0f, cost) * Mathf.Max(0f, CommanderSettings.ConstructionSecondsPerCash);
        return Mathf.Max(1f, Mathf.Max(CommanderSettings.MinimumConstructionSeconds, seconds));
    }

    /// <summary>
    /// Finds a buildable ground point where the player is aiming: a raycast from the screen position down onto the
    /// world, rejecting water and anything too steep to build on.
    /// </summary>
    internal static bool TryFindPlacementPoint(Vector2 screenPosition, out GlobalPosition position, out string error)
    {
        position = default;
        error = string.Empty;
        if (!CommanderGameAccess.TryRaycastWorldPosition(screenPosition, out GlobalPosition hit) || hit.y < 1f)
        {
            error = "Aim at solid ground to place the building.";
            return false;
        }

        Vector3 local = hit.ToLocalPosition();
        if (!Physics.Raycast(local + Vector3.up * 50f, Vector3.down, out RaycastHit ground, 500f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
        {
            error = "No ground under the cursor.";
            return false;
        }

        if (ground.normal.y < MinimumGroundNormalY)
        {
            error = "That ground is too steep to build on.";
            return false;
        }

        position = ground.point.ToGlobalPosition();
        return true;
    }

    /// <summary>
    /// Server: validate a build order and hand it to the build-order service, which tasks a builder to drive to the
    /// spot and construct the building when it arrives (owner: no builder-distance rule on placement; the builder
    /// travels). A factory needs a product; an emplacement has none. The cash is charged now and
    /// refunded if the order is dropped, so a build can never be free.
    /// </summary>
    internal static bool TryOrderBuilding(
        FactionHQ hq,
        string buildingKey,
        string productKey,
        GlobalPosition groundPosition,
        float yawDegrees,
        out string error,
        uint builderId = 0u)
    {
        if (hq == null || hq.faction == null)
        {
            error = "No faction.";
            return false;
        }

        if (!CommanderStateService.TryGetState(hq, out CommanderState state))
        {
            error = "No Commander state.";
            return false;
        }

        if (!CommanderFactoryCatalog.TryGetBuildableDefinition(buildingKey, out BuildingDefinition definition))
        {
            error = "That building cannot be built.";
            return false;
        }

        bool isFactory = CommanderFactoryCatalog.IsFactoryKey(buildingKey);
        if (isFactory && !CommanderFactoryCatalog.TryResolveProductForFactory(buildingKey, productKey, out UnitDefinition _))
        {
            error = CommanderFactoryCatalog.IsShipyardKey(buildingKey)
                ? "Choose a ground vehicle or a ship for the factory to produce."
                : "Choose a vehicle for the factory to produce.";
            return false;
        }

        if (!isFactory)
        {
            productKey = string.Empty;
        }

        if (!TryValidatePlacement(definition, groundPosition, out error))
        {
            return false;
        }

        // A rebuild ordered by right-clicking a ruin carries the selected builder (M11-U); every other order lets
        // the closest free builder answer it. A named builder that is no longer usable is simply not passed on and
        // the wait list picks the closest one instead of refusing the order.
        Unit builder = null!;
        if (builderId != 0u
            && new PersistentID { Id = builderId }.TryGetUnit(out Unit chosen)
            && chosen != null
            && !chosen.disabled
            && IsBuilder(chosen)
            && CommanderGameAccess.IsFriendlyUnit(chosen, hq)
            && CommanderBuildOrderService.IsBuilderAvailable(chosen))
        {
            builder = chosen;
        }
        else
        {
            TryFindNearestBuilder(hq, groundPosition.ToLocalPosition(), out builder, out _);
        }

        float cost = CommanderFactoryCatalog.GetBuildCost(buildingKey);
        string buildingLabel = CommanderFactoryCatalog.GetBuildingLabel(buildingKey);
        if (!CommanderEconomyService.TrySpend(hq, state, cost, $"construction: {buildingLabel}", out error))
        {
            return false;
        }

        if (!CommanderBuildOrderService.TryAdd(
            hq,
            buildingKey,
            productKey,
            groundPosition,
            yawDegrees,
            cost,
            builder,
            out error))
        {
            CommanderEconomyService.Credit(hq, state, cost, $"refund: {buildingLabel}");
            return false;
        }

        return true;
    }

    /// <summary>
    /// Server: raise the building a builder has finished. Charges nothing (the order already did); the caller
    /// refunds the cost when the spawn fails. A factory starts producing its one product; an emplacement is just
    /// registered as a Commander building.
    /// </summary>
    internal static bool TrySpawnOrderedBuilding(
        FactionHQ hq,
        string buildingKey,
        string productKey,
        GlobalPosition groundPosition,
        float yawDegrees,
        out string error)
    {
        if (hq == null || hq.faction == null)
        {
            error = "No faction.";
            return false;
        }

        if (!CommanderFactoryCatalog.TryGetBuildableDefinition(buildingKey, out BuildingDefinition definition))
        {
            error = "That building cannot be built.";
            return false;
        }

        bool isFactory = CommanderFactoryCatalog.IsFactoryKey(buildingKey);
        UnitDefinition product = null!;
        if (isFactory && !CommanderFactoryCatalog.TryResolveProductForFactory(buildingKey, productKey, out product))
        {
            error = "Choose a vehicle for the factory to produce.";
            return false;
        }

        Spawner? spawner = NetworkSceneSingleton<Spawner>.i;
        NetworkManagerNuclearOption? manager = NetworkManagerNuclearOption.i;
        if (spawner == null || manager == null || !manager.Server.Active)
        {
            error = "Buildings can only be built by the host.";
            return false;
        }

        float cost = CommanderFactoryCatalog.GetBuildCost(buildingKey);
        string buildingLabel = CommanderFactoryCatalog.GetBuildingLabel(buildingKey);
        Vector3 localPosition = groundPosition.ToLocalPosition() + Vector3.up * definition.spawnOffset.y;
        Quaternion rotation = Quaternion.Euler(0f, yawDegrees, 0f);
        NuclearOption.SavedMission.SavedBuilding.FactoryOptions? options = isFactory
            ? new NuclearOption.SavedMission.SavedBuilding.FactoryOptions
            {
                productionType = productKey,
                productionTime = CommanderProductionRules.GetSeconds(product),
            }
            : null;

        Building? building;
        try
        {
            building = spawner.SpawnBuilding(
                definition.unitPrefab,
                localPosition.ToGlobalPosition(),
                rotation,
                hq,
                null,
                $"NOC_BUILDING_{buildingKey}_{Time.frameCount}",
                false,
                options);
        }
        catch (System.Exception exception)
        {
            CommanderPlugin.Log.LogError($"Commander building spawn failed: {exception}");
            error = "The building could not be placed.";
            return false;
        }

        if (building == null)
        {
            error = "The building could not be placed.";
            return false;
        }

        CommanderOwnershipService.RegisterBuilding(hq, building, cost);

        // Supply structures arrive stocked (M11-O, owner report): a built munitions depot or bunker starts with full
        // ammunition (and its prefab warhead load), and a built vehicle depot is ready to dispense at once.
        if (CommanderFactoryCatalog.IsSupplyKey(buildingKey))
        {
            CommanderSupplyService.FillOnBuild(building, definition);
        }

        if (!isFactory)
        {
            CommanderProductionService.SetStatus($"{buildingLabel} built.");
            error = string.Empty;
            return true;
        }

        if (!CommanderProductionService.TryStartOwned(hq, building, productKey, out error))
        {
            // The building exists and is paid for; report why it is idle instead of pretending it works.
            CommanderPlugin.Log.LogWarning($"Commander factory placed but idle: {error}");
            CommanderProductionService.SetStatus(error);
        }
        else
        {
            CommanderProductionService.SetStatus($"{buildingLabel} building {CommanderGameAccess.GetUnitDefinitionLabel(product)}.");
        }

        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Public placement check for the ghost preview: same rules as the real order, so what the ghost tints green is
    /// exactly what will be accepted (U3).
    /// </summary>
    internal static bool TryValidatePlacementFor(string? buildingKey, GlobalPosition groundPosition, out string error)
    {
        if (!CommanderFactoryCatalog.TryGetBuildableDefinition(buildingKey, out BuildingDefinition definition))
        {
            error = "That building cannot be built.";
            return false;
        }

        return TryValidatePlacement(definition, groundPosition, out error);
    }

    /// <summary>Rejects a spot that is underwater, on a steep face, or already occupied.</summary>
    private static bool TryValidatePlacement(BuildingDefinition definition, GlobalPosition groundPosition, out string error)
    {
        Vector3 local = groundPosition.ToLocalPosition();
        if (WaterManager.IsUnderWater(local, out _))
        {
            error = "Cannot build underwater.";
            return false;
        }

        if (!Physics.Raycast(local + Vector3.up * 50f, Vector3.down, out RaycastHit ground, 500f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
        {
            error = "No ground to build on there.";
            return false;
        }

        if (ground.normal.y < MinimumGroundNormalY)
        {
            error = "That ground is too steep to build on.";
            return false;
        }

        float footprint = Mathf.Max(
            definition.length,
            definition.width,
            CommanderFactoryCatalog.IsFactoryBuilding(definition) ? 20f : 8f);
        if (footprint <= 0f)
        {
            error = "Unknown footprint.";
            return false;
        }

        if (TryFindBlockingStructure(local, footprint + ExtraBuildingSpacingMeters))
        {
            error = "Something is already standing there.";
            return false;
        }

        if (TryFindBlockingUnit(local, footprint + SpacingMarginMeters))
        {
            error = "A unit is standing there.";
            return false;
        }

        // No builder-distance rule here any more (owner): the order is placed and a builder drives to the spot
        // instead - see CommanderConstructionService.TryAssignBuilder.
        error = string.Empty;
        return true;
    }

    /// <summary>True when this unit is a builder: a repair-capable vehicle (CEV, jackknife, heavy CEV).</summary>
    internal static bool IsBuilder(Unit? unit)
    {
        return unit != null && !unit.disabled && unit.GetComponentInChildren<Repairer>(true) != null;
    }

    /// <summary>
    /// Picks the builder that will answer a build order: the closest free friendly builder to the site. A builder
    /// already tasked to another build order, or one with a repair job in hand, is not reassigned (owner); a
    /// builder that finished its build or is idling is free again. Building is only the builder's job, so without
    /// a free one the order is refused.
    ///
    /// <para>This is the <b>automatic</b> pick, so a builder further away than <paramref name="maxDistance"/>
    /// (0 or less = no limit, default <see cref="CommanderSettings.BuilderAssignRangeMeters"/>) is not sent: the
    /// paid order waits instead of dragging a unit across the map (owner report, U17). A builder the player assigns
    /// by hand never goes through here.</para>
    /// </summary>
    internal static bool TryFindNearestBuilder(
        FactionHQ? hq,
        Vector3 localPosition,
        out Unit builder,
        out float distance,
        float maxDistance = -1f)
    {
        builder = null!;
        distance = float.MaxValue;
        if (hq?.factionUnits == null)
        {
            return false;
        }

        float limit = maxDistance < 0f ? CommanderSettings.BuilderAssignRangeMeters : maxDistance;
        Mirage.Collections.SyncList<PersistentID> unitIds = hq.factionUnits;
        for (int i = 0; i < unitIds.Count; i++)
        {
            if (!unitIds[i].TryGetUnit(out Unit unit)
                || !IsBuilder(unit)
                || !CommanderBuildOrderService.IsBuilderAvailable(unit))
            {
                continue;
            }

            float candidate = CommanderGameAccess.HorizontalDistance(unit.transform.position, localPosition);
            if (candidate < distance && (limit <= 0f || candidate <= limit))
            {
                distance = candidate;
                builder = unit;
            }
        }

        return builder != null;
    }

    /// <summary>
    /// Every free friendly builder of the faction, so a caller matching several sites can measure each builder
    /// once instead of walking the faction per site (M9 assignment pass). The buffer is filled from scratch: a
    /// caller reusing a scratch list must never measure or assign a builder that is gone or already tasked
    /// (owner log: a stale entry in the list threw a NullReferenceException on its destroyed transform every
    /// tick and stopped the whole build pass).
    /// </summary>
    internal static void CollectFreeBuilders(FactionHQ? hq, List<Unit> into)
    {
        into.Clear();
        if (hq?.factionUnits == null)
        {
            return;
        }

        Mirage.Collections.SyncList<PersistentID> unitIds = hq.factionUnits;
        for (int i = 0; i < unitIds.Count; i++)
        {
            if (unitIds[i].TryGetUnit(out Unit unit)
                && unit != null
                && IsBuilder(unit)
                && CommanderBuildOrderService.IsBuilderAvailable(unit))
            {
                into.Add(unit);
            }
        }
    }

    /// <summary>
    /// How fast this builder raises a building relative to the tuned reference (D28): the builder's own
    /// <c>Repairer.repairRate</c> - the base game's repair speed, read at runtime - divided by
    /// <see cref="CommanderSettings.BuilderReferenceRepairRate"/>, so a CEV and a jackknife do not build at the same
    /// rate. 1 (the tuned speed) when no rate can be read, clamped so a strange prefab value cannot stall or finish
    /// a build instantly.
    /// </summary>
    internal static float GetBuildSpeedFactor(Unit? builder)
    {
        float rate = GetRepairRate(builder);
        float reference = CommanderSettings.BuilderReferenceRepairRate;
        if (rate <= 0f || reference <= 0f)
        {
            return 1f;
        }

        return Mathf.Clamp(rate / reference, MinimumBuildSpeedFactor, MaximumBuildSpeedFactor);
    }

    /// <summary>The private <c>repairRate</c> of the unit's <see cref="Repairer"/>, 0 when there is none.</summary>
    private static float GetRepairRate(Unit? builder)
    {
        Repairer? repairer = builder?.GetComponentInChildren<Repairer>(true);
        if (repairer == null)
        {
            return 0f;
        }

        if (RepairRateField == null)
        {
            return 0f;
        }

        object? value = RepairRateField.GetValue(repairer);
        return value is float rate ? rate : 0f;
    }

    /// <summary>
    /// The ground footprint of a building definition: full length along its forward axis and full width across it.
    /// Shared by the placement ghost, the pending-build marker and the builder approach rule, so all three agree on
    /// where the building will actually stand.
    /// </summary>
    internal static void GetFootprint(string? buildingKey, out float length, out float width)
    {
        length = FallbackFootprintLength;
        width = FallbackFootprintWidth;
        float minimumAxis = CommanderFactoryCatalog.IsFactoryKey(buildingKey)
            ? MinimumFootprintAxis
            : MinimumStructureFootprintAxis;
        if (CommanderFactoryCatalog.TryGetBuildableDefinition(buildingKey, out BuildingDefinition definition))
        {
            length = Mathf.Max(minimumAxis, definition.length);
            width = Mathf.Max(minimumAxis, definition.width);
        }
    }

    /// <summary>
    /// Horizontal distance from a point to the outside of the building footprint (0 when the point is inside it).
    /// The builder counts as touching the outline once this distance is within a few metres.
    /// </summary>
    internal static float HorizontalDistanceToFootprint(
        Vector3 centre,
        float yawDegrees,
        string? buildingKey,
        Vector3 point,
        out bool inside)
    {
        GetFootprint(buildingKey, out float length, out float width);
        ToFootprintLocal(centre, yawDegrees, point, out float u, out float v);
        float halfWidth = width * 0.5f;
        float halfLength = length * 0.5f;
        float dx = Mathf.Abs(u) - halfWidth;
        float dz = Mathf.Abs(v) - halfLength;
        if (dx <= 0f && dz <= 0f)
        {
            inside = true;
            return 0f;
        }

        inside = false;
        float outsideX = Mathf.Max(dx, 0f);
        float outsideZ = Mathf.Max(dz, 0f);
        return Mathf.Sqrt(outsideX * outsideX + outsideZ * outsideZ);
    }

    /// <summary>True when the point lies inside (or within <paramref name="marginMeters"/> of) the ground footprint.</summary>
    internal static bool ContainsFootprintPoint(
        Vector3 centre,
        float yawDegrees,
        string? buildingKey,
        Vector3 point,
        float marginMeters = 0f)
    {
        GetFootprint(buildingKey, out float length, out float width);
        ToFootprintLocal(centre, yawDegrees, point, out float u, out float v);
        return Mathf.Abs(u) <= width * 0.5f + marginMeters
            && Mathf.Abs(v) <= length * 0.5f + marginMeters;
    }

    /// <summary>
    /// A point just outside the footprint outline on the side facing <paramref name="from"/>. The builder drives
    /// there and starts raising the factory when it touches the outline instead of having to drive to the centre
    /// (the centre is inside the building that is about to be spawned, which stranded builders on large factories).
    /// </summary>
    internal static Vector3 GetFootprintApproachPoint(
        Vector3 centre,
        float yawDegrees,
        string? buildingKey,
        Vector3 from,
        float standoffMeters)
    {
        GetFootprint(buildingKey, out float length, out float width);
        float halfWidth = width * 0.5f;
        float halfLength = length * 0.5f;
        Quaternion rotation = Quaternion.Euler(0f, yawDegrees, 0f);
        ToFootprintLocal(centre, yawDegrees, from, out float u, out float v);

        Vector3 boundaryLocal;
        Vector3 outwardLocal;
        if (Mathf.Abs(u) <= halfWidth && Mathf.Abs(v) <= halfLength)
        {
            float exitX = halfWidth - Mathf.Abs(u);
            float exitZ = halfLength - Mathf.Abs(v);
            if (exitX <= exitZ)
            {
                float sign = u >= 0f ? 1f : -1f;
                outwardLocal = new Vector3(sign, 0f, 0f);
                boundaryLocal = new Vector3(sign * halfWidth, 0f, v);
            }
            else
            {
                float sign = v >= 0f ? 1f : -1f;
                outwardLocal = new Vector3(0f, 0f, sign);
                boundaryLocal = new Vector3(u, 0f, sign * halfLength);
            }
        }
        else
        {
            float clampedU = Mathf.Clamp(u, -halfWidth, halfWidth);
            float clampedV = Mathf.Clamp(v, -halfLength, halfLength);
            boundaryLocal = new Vector3(clampedU, 0f, clampedV);
            Vector3 outward = new Vector3(u - clampedU, 0f, v - clampedV);
            outwardLocal = outward.sqrMagnitude > 0.0001f ? outward.normalized : Vector3.forward;
        }

        Vector3 targetLocal = boundaryLocal + outwardLocal * Mathf.Max(0.5f, standoffMeters);
        Vector3 target = centre + rotation * targetLocal;
        target.y = centre.y;
        return target;
    }

    /// <summary>
    /// The building's "front" for the placement ghost (M11-P, O22): the point and outward direction the arrow on the
    /// footprint points at. A prefab with its own exit - a vehicle depot's spawn rail, the transform the base game
    /// pushes a spawned vehicle along (<c>VehicleDepot.MoveVehicleFromDepot</c>) - uses that transform, so the player
    /// sees which way units will actually come out; every other building shows the footprint's forward edge. The
    /// point is on the ground plane at the given centre (the caller adds its own vertical lift).
    /// </summary>
    internal static void GetFrontMarker(
        Vector3 groundCentre,
        float yawDegrees,
        string? buildingKey,
        out Vector3 frontPoint,
        out bool isExit)
    {
        GetFootprint(buildingKey, out float length, out float width);
        Quaternion rotation = Quaternion.Euler(0f, yawDegrees, 0f);
        Vector3 forward = rotation * Vector3.forward;
        frontPoint = groundCentre + forward * (length * 0.5f + FrontMarkerStandoffMeters);
        frontPoint.y = groundCentre.y;
        isExit = false;

        if (!CommanderFactoryCatalog.TryGetBuildableDefinition(buildingKey, out BuildingDefinition definition)
            || definition.unitPrefab == null)
        {
            return;
        }

        Transform root = definition.unitPrefab.transform;
        VehicleDepot? depot = definition.unitPrefab.GetComponentInChildren<VehicleDepot>(true);
        Transform? exit = depot != null ? CommanderGameAccess.GetDepotSpawnTransform(depot) : null;
        if (exit == null || ReferenceEquals(exit, root))
        {
            return;
        }

        // The prefab's own frames: the exit's direction and position expressed in the prefab root's space, so the
        // placement yaw turns them the same way it turns the building.
        Vector3 localDirection = root.InverseTransformDirection(exit.forward);
        localDirection.y = 0f;
        if (localDirection.sqrMagnitude < 0.0001f)
        {
            return;
        }

        localDirection.Normalize();
        Vector3 localPoint = root.InverseTransformPoint(exit.position);
        localPoint.y = 0f;
        Vector3 worldDirection = rotation * localDirection;
        frontPoint = groundCentre + rotation * localPoint + worldDirection * FrontMarkerStandoffMeters;
        frontPoint.y = groundCentre.y;
        isExit = true;
    }

    private static void ToFootprintLocal(Vector3 centre, float yawDegrees, Vector3 point, out float u, out float v)
    {
        Vector3 delta = point - centre;
        delta.y = 0f;
        Vector3 local = Quaternion.Inverse(Quaternion.Euler(0f, yawDegrees, 0f)) * delta;
        u = local.x;
        v = local.z;
    }

    private static bool TryFindBlockingStructure(Vector3 localPosition, float radius)
    {
        Building[] buildings = Object.FindObjectsByType<Building>(FindObjectsSortMode.None);
        for (int i = 0; i < buildings.Length; i++)
        {
            Building building = buildings[i];
            if (building == null || building.disabled)
            {
                continue;
            }

            if (CommanderGameAccess.HorizontalDistance(building.transform.position, localPosition) <= radius)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Ground vehicles and ships only. Containers, scenery and dismounted pilots are <see cref="Unit"/>s too, but
    /// they are not something a factory has to make room for - counting them marked open desert as occupied.
    /// </summary>
    private static bool TryFindBlockingUnit(Vector3 localPosition, float radius)
    {
        Unit[] units = Object.FindObjectsByType<Unit>(FindObjectsSortMode.None);
        for (int i = 0; i < units.Length; i++)
        {
            Unit unit = units[i];
            if (unit == null || unit.disabled || unit is not (GroundVehicle or Ship))
            {
                continue;
            }

            if (CommanderGameAccess.HorizontalDistance(unit.transform.position, localPosition) <= radius)
            {
                return true;
            }
        }

        return false;
    }
}
