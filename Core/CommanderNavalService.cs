using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using RoadPathfinding;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// M7 naval launch (D9, D26, D29). A shipyard (<c>factory_large</c>) produces ships into the Commander reserve;
/// launching takes one ship out of the reserve, spawns it at the faction's <b>sea spawn point</b> and sends it to
/// the selected water rally point. Server only: the client sends the <c>LaunchShip</c> intent.
///
/// <para><b>Sea spawn point.</b> The mod owns this concept: it is the mod's own point on the map edge, not a game
/// concept such as the sea-lane entry. It is the point on the map edge farthest from the enemy - the candidate
/// with the greatest distance to the nearest enemy anchor, tie-broken towards a friendly airbase and towards the
/// border. Candidates are water points inside the map and inside the edge band (the map border itself is sampled
/// when a map offers no navigable waypoint there), each one checked for deep water under the keel and for being
/// reachable by ship steering, so a launched ship is afloat and can actually sail to its rally. It is computed
/// once per faction per map and cached, and recomputed when the map changes.</para>
///
/// <para><b>Float height</b> (verified against the 0.35.4 build and its asset data): the water surface is the global
/// plane y = 0, and a ship's pivot must sit <c>UnitDefinition.spawnOffset.y</c> above it - 7.5 m for the Corvette,
/// 6.0 Frigate, 7.1 Destroyer, 5.5 carriers, 2.5 patrol boat. That is what the base game itself does
/// (<c>VehicleDepot.TrySpawnVehicle</c> and <c>EncyclopediaBrowser.SpawnUnit</c> both add <c>spawnOffset.y</c> to
/// the global position), and <c>Ship.CheckShipBuoyancy</c> disables a ship whose pivot is deeper below the surface
/// than that. Spawning at y = 0 puts the hull 7.5 m under water, buoyancy throws it out of the sea and it falls
/// back - the reason a launched ship used to drop out of the sky.</para>
/// </summary>
internal static class CommanderNavalService
{
    /// <summary>Minimum width of the band along the map edge that is searched for a sea spawn point.</summary>
    private const float MinimumEdgeBandMeters = 2000f;

    /// <summary>The edge band as a fraction of the map's shorter side, on top of <see cref="MinimumEdgeBandMeters"/>.</summary>
    private const float EdgeBandMapFraction = 0.08f;

    /// <summary>How far a clicked rally point may be from navigable water before the launch is refused.</summary>
    private const float MaximumRallySnapMeters = 12000f;

    private const float StatusDurationSeconds = 6f;
    private const float MoveOrderRetrySeconds = 3f;

    /// <summary>How far the ship's pivot may end up from its intended float height before it is corrected.</summary>
    private const float FloatHeightToleranceMeters = 1f;

    /// <summary>Where the downward water sample starts, above the sea plane, and how far it reaches.</summary>
    private const float WaterSampleOriginAboveSeaMeters = 12000f;

    private const float WaterSampleRangeMeters = 20000f;

    /// <summary>Minimum water depth under the keel for a sea spawn point to count as deep water.</summary>
    private const float MinimumShipDepthMeters = 8f;

    /// <summary>
    /// How far the sea spawn point may sit from the game's navigable water graph. Ships steer along that graph
    /// (<c>ShipAI.SetDestination</c> pathfinds on <c>LevelInfo.seaLanes</c>), so a spawn point off the graph strands a
    /// launched ship - but the graph is only used to confirm the water is sailable, never to choose the point: the
    /// point itself is always a map-edge water point chosen by the mod.
    /// </summary>
    private const float NavigableWaterToleranceMeters = 900f;

    private sealed class LaunchCandidate
    {
        internal GlobalPosition SeaPoint;
        internal float EdgeDistance;
        internal float DistanceToSpawnPoint;
        internal bool SameEdge;
    }

    private sealed class QueuedLaunch
    {
        internal FactionHQ? Hq;
        internal string Key = string.Empty;
        internal GlobalPosition RallyPoint;
        internal int Count;
    }

    /// <summary>A launched ship whose move order could not be given yet; retried for a couple of seconds.</summary>
    private sealed class PendingMove
    {
        internal Ship? Ship;
        internal GlobalPosition Destination;
        internal float ExpiresAt;
    }

    /// <summary>
    /// Diagnostic: a freshly launched ship is followed for a few seconds and its real position logged against the
    /// requested sea spawn point, so a report of "the ship is not where it should be" can be told apart from the
    /// mod asking for the wrong place.
    /// </summary>
    private sealed class LaunchWatch
    {
        internal Ship? Ship;
        internal GlobalPosition RequestedGlobal;
        internal float NextLogAt;
        internal int Logged;
    }

    private static readonly List<LaunchCandidate> launchCandidates = new();
    private static readonly List<QueuedLaunch> queuedLaunches = new();
    private static readonly List<PendingMove> pendingMoves = new();
    private static readonly List<LaunchWatch> launchWatches = new();
    private static readonly Dictionary<FactionHQ, GlobalPosition> spawnPointByHq = new();
    private static readonly List<GlobalPosition> enemyAnchorScratch = new();
    private static LevelInfo? spawnPointMapLevel;
    private static Vector2 spawnPointMapSize;
    private static float statusUntil;
    private static string statusText = string.Empty;

    internal static string StatusText => Time.unscaledTime <= statusUntil ? statusText : string.Empty;

    internal static void SetStatus(string? text)
    {
        statusText = text ?? string.Empty;
        statusUntil = Time.unscaledTime + StatusDurationSeconds;
    }

    /// <summary>
    /// True when this map has a usable sea spawn point for the faction (deep, clear water on the map edge to launch
    /// from). The launching player sees the reason on the naval panel when it is false.
    /// </summary>
    internal static bool HasSeaSpawnPoint(FactionHQ hq)
    {
        return EnsureSeaSpawnPoint(hq, out _);
    }

    /// <summary>
    /// The faction's sea spawn point for the current map (D29): the map-edge water point farthest from the enemy.
    /// Cached per faction for the rest of the match and recomputed when the map changes, so a mission change can
    /// never reuse the previous map's coordinate.
    /// </summary>
    internal static bool EnsureSeaSpawnPoint(FactionHQ hq, out GlobalPosition spawnPoint)
    {
        spawnPoint = default;
        if (hq == null || hq.faction == null)
        {
            return false;
        }

        DropSpawnPointCacheIfMapChanged();

        if (spawnPointByHq.TryGetValue(hq, out spawnPoint))
        {
            return true;
        }

        if (!TryComputeSeaSpawnPoint(hq, out spawnPoint, out float enemyDistance, out float airbaseDistance, out float edgeDistance))
        {
            return false;
        }

        spawnPointByHq[hq] = spawnPoint;
        CommanderPlugin.Log.LogInfo(
            $"Commander sea spawn point for {hq.faction.factionName}: ({spawnPoint.x:0}, {spawnPoint.y:0}, {spawnPoint.z:0}) "
            + $"on the map edge ({edgeDistance:0} m inside); nearest enemy {enemyDistance:0} m, "
            + $"nearest friendly airbase {airbaseDistance:0} m.");
        return true;
    }

    internal static void ResetSession()
    {
        spawnPointByHq.Clear();
        queuedLaunches.Clear();
        pendingMoves.Clear();
        launchWatches.Clear();
        launchCandidates.Clear();
        enemyAnchorScratch.Clear();
        spawnPointMapLevel = null;
        spawnPointMapSize = default;
        statusUntil = 0f;
        statusText = string.Empty;
    }

    private static void DropSpawnPointCacheIfMapChanged()
    {
        LevelInfo? levelInfo = NetworkSceneSingleton<LevelInfo>.i;
        Vector2 mapSize = levelInfo?.LoadedMapSettings != null
            ? levelInfo.LoadedMapSettings.MapSize
            : default;
        if (spawnPointByHq.Count == 0)
        {
            spawnPointMapLevel = levelInfo;
            spawnPointMapSize = mapSize;
            return;
        }

        bool sameMap = ReferenceEquals(spawnPointMapLevel, levelInfo)
            && Mathf.Approximately(spawnPointMapSize.x, mapSize.x)
            && Mathf.Approximately(spawnPointMapSize.y, mapSize.y);
        if (sameMap)
        {
            return;
        }

        spawnPointByHq.Clear();
        launchCandidates.Clear();
        spawnPointMapLevel = levelInfo;
        spawnPointMapSize = mapSize;
        CommanderPlugin.Log.LogInfo("Commander sea spawn point cache cleared: the map changed.");
    }

    /// <summary>
    /// The water surface is the global plane y = 0. A map coordinate can carry any height (sea-lane waypoints reach
    /// 130 m on some maps), which is never where a ship floats, so every ship position is flattened to it.
    /// </summary>
    private static GlobalPosition AtSeaLevel(GlobalPosition point)
    {
        return new GlobalPosition(point.x, 0f, point.z);
    }

    /// <summary>
    /// The global spawn position of a ship: on the sea surface plus the definition's own float height
    /// (<c>UnitDefinition.spawnOffset.y</c>), exactly like the base game spawns vehicles and ships.
    /// </summary>
    private static GlobalPosition ShipSpawnPosition(ShipDefinition definition, GlobalPosition seaPoint)
    {
        float floatHeight = definition != null ? definition.spawnOffset.y : 0f;
        return new GlobalPosition(seaPoint.x, floatHeight, seaPoint.z);
    }

    /// <summary>How far inside the map a global point is: the smaller of its two distances to the map bounds.</summary>
    private static bool TryGetEdgeDistance(GlobalPosition point, float halfWidth, float halfHeight, out float edgeDistance)
    {
        edgeDistance = Mathf.Min(halfWidth - Mathf.Abs(point.x), halfHeight - Mathf.Abs(point.z));
        return edgeDistance >= 0f;
    }

    private static float GetEdgeBand(MapSettings mapSettings)
    {
        return Mathf.Max(
            MinimumEdgeBandMeters,
            Mathf.Min(mapSettings.MapSize.x, mapSettings.MapSize.y) * EdgeBandMapFraction);
    }

    /// <summary>
    /// Collects the sea spawn candidates: every navigable-water waypoint that lies inside the map and inside the
    /// edge band (the game's ship navigation graph is the only complete list of sailable water on a map). When a map
    /// has no such waypoint the border itself is sampled instead, so the mod still finds a sea spawn point.
    /// </summary>
    private static void CollectSeaSpawnCandidates(MapSettings mapSettings)
    {
        launchCandidates.Clear();
        float halfWidth = mapSettings.MapSize.x * 0.5f;
        float halfHeight = mapSettings.MapSize.y * 0.5f;
        float band = GetEdgeBand(mapSettings);

        RoadNetwork? navigableWater = NetworkSceneSingleton<LevelInfo>.i?.seaLanes;
        if (navigableWater != null && navigableWater.Exists())
        {
            foreach (Road road in navigableWater.roads)
            {
                if (road?.points == null)
                {
                    continue;
                }

                for (int i = 0; i < road.points.Count; i++)
                {
                    GlobalPosition point = road.points[i];
                    if (!TryGetEdgeDistance(point, halfWidth, halfHeight, out float edgeDistance)
                        || edgeDistance > band)
                    {
                        continue;
                    }

                    launchCandidates.Add(new LaunchCandidate
                    {
                        SeaPoint = AtSeaLevel(point),
                        EdgeDistance = edgeDistance,
                    });
                }
            }
        }

        if (launchCandidates.Count > 0)
        {
            return;
        }

        // No navigable waypoint in the band: sample the border itself (a grid inside the edge band of the whole
        // rectangle). The spacing follows the band width so a large map does not turn into thousands of raycasts.
        float step = Mathf.Max(500f, band * 0.25f);
        for (float inset = step * 0.5f; inset <= band; inset += step)
        {
            float minX = -halfWidth + inset;
            float maxX = halfWidth - inset;
            float minZ = -halfHeight + inset;
            float maxZ = halfHeight - inset;
            if (minX > maxX || minZ > maxZ)
            {
                break;
            }

            for (float x = minX; x <= maxX; x += step)
            {
                AddBorderCandidate(x, maxZ, halfWidth, halfHeight);
                AddBorderCandidate(x, minZ, halfWidth, halfHeight);
            }

            for (float z = minZ + step; z <= maxZ - step; z += step)
            {
                AddBorderCandidate(maxX, z, halfWidth, halfHeight);
                AddBorderCandidate(minX, z, halfWidth, halfHeight);
            }
        }
    }

    private static void AddBorderCandidate(float x, float z, float halfWidth, float halfHeight)
    {
        var point = new GlobalPosition(x, 0f, z);
        if (!TryGetEdgeDistance(point, halfWidth, halfHeight, out float edgeDistance))
        {
            return;
        }

        launchCandidates.Add(new LaunchCandidate
        {
            SeaPoint = point,
            EdgeDistance = edgeDistance,
        });
    }

    /// <summary>
    /// True when a ship may be launched at this sea-surface point: deep water under the keel (a downward probe from
    /// well above the sea finds land or shallow seabed and refuses; no hit means open sea) and sailable, i.e. within
    /// <see cref="NavigableWaterToleranceMeters"/> of the ship navigation graph so the launched ship can actually
    /// steer to its rally point.
    /// </summary>
    private static bool IsLaunchableWater(
        GlobalPosition seaPoint,
        float requiredDepth,
        out float terrainDepth,
        out float navigableDistance)
    {
        Vector3 local = AtSeaLevel(seaPoint).ToLocalPosition();
        float localSeaY = Datum.LocalSeaY;
        Vector3 origin = new(local.x, localSeaY + WaterSampleOriginAboveSeaMeters, local.z);
        if (Physics.Raycast(
                origin,
                Vector3.down,
                out RaycastHit hit,
                WaterSampleRangeMeters,
                PhysicsLayers.StaticsMask,
                QueryTriggerInteraction.Ignore))
        {
            terrainDepth = localSeaY - hit.point.y;
            if (terrainDepth < requiredDepth)
            {
                navigableDistance = 0f;
                return false;
            }
        }
        else
        {
            terrainDepth = float.PositiveInfinity;
        }

        navigableDistance = DistanceToNavigableWater(seaPoint);
        return navigableDistance <= NavigableWaterToleranceMeters;
    }

    /// <summary>Horizontal distance from a point to the nearest navigable-water waypoint.</summary>
    private static float DistanceToNavigableWater(GlobalPosition seaPoint)
    {
        RoadNetwork? navigableWater = NetworkSceneSingleton<LevelInfo>.i?.seaLanes;
        if (navigableWater == null
            || !navigableWater.Exists()
            || !navigableWater.TryGetNearestPoint(seaPoint, out GlobalPosition nearest, out _, out _))
        {
            return 0f;
        }

        float dx = seaPoint.x - nearest.x;
        float dz = seaPoint.z - nearest.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>
    /// Picks the sea spawn point: the sailable map-edge water point farthest from the enemy, tie-broken towards a
    /// friendly airbase and towards the border. Only points that are deep water and reachable by ship steering are
    /// eligible, so the launched ship is always afloat and can sail to its rally.
    /// </summary>
    private static bool TryComputeSeaSpawnPoint(
        FactionHQ hq,
        out GlobalPosition spawnPoint,
        out float enemyDistance,
        out float airbaseDistance,
        out float edgeDistance)
    {
        spawnPoint = default;
        enemyDistance = 0f;
        airbaseDistance = 0f;
        edgeDistance = 0f;

        LevelInfo? levelInfo = NetworkSceneSingleton<LevelInfo>.i;
        MapSettings? mapSettings = levelInfo?.LoadedMapSettings;
        if (mapSettings == null)
        {
            return false;
        }

        CollectSeaSpawnCandidates(mapSettings);
        if (launchCandidates.Count == 0)
        {
            CommanderPlugin.Log.LogWarning(
                "Commander sea spawn point: the map edge has no water candidate at all; ships cannot be launched on this map.");
            return false;
        }

        enemyAnchorScratch.Clear();
        CollectEnemyAnchors(hq);

        float bestScore = float.MinValue;
        float bestTerrainDepth = 0f;
        float bestNavigableDistance = 0f;
        int rejectedDry = 0;
        int rejectedUnreachable = 0;
        bool found = false;
        for (int i = 0; i < launchCandidates.Count; i++)
        {
            LaunchCandidate candidate = launchCandidates[i];
            if (!IsLaunchableWater(
                    candidate.SeaPoint,
                    MinimumShipDepthMeters,
                    out float terrainDepth,
                    out float navigableDistance))
            {
                if (terrainDepth < MinimumShipDepthMeters)
                {
                    rejectedDry++;
                }
                else
                {
                    rejectedUnreachable++;
                }

                continue;
            }

            float candidateEnemyDistance = GetNearestEnemyDistance(candidate.SeaPoint, mapSettings.MapSize);
            float candidateAirbaseDistance = GetNearestFriendlyAirbaseDistance(hq, candidate.SeaPoint);
            float score = candidateEnemyDistance - candidateAirbaseDistance * 0.1f - candidate.EdgeDistance;
            if (score <= bestScore)
            {
                continue;
            }

            bestScore = score;
            spawnPoint = candidate.SeaPoint;
            enemyDistance = candidateEnemyDistance;
            airbaseDistance = candidateAirbaseDistance;
            edgeDistance = candidate.EdgeDistance;
            bestTerrainDepth = terrainDepth;
            bestNavigableDistance = navigableDistance;
            found = true;
        }

        if (!found)
        {
            CommanderPlugin.Log.LogWarning(
                $"Commander sea spawn point: none of the {launchCandidates.Count} map-edge water candidates is usable "
                + $"({rejectedDry} on land or too shallow, {rejectedUnreachable} off the ship navigation graph).");
            return false;
        }

        CommanderPlugin.Log.LogInfo(
            $"Commander sea spawn point check: {launchCandidates.Count} map-edge candidates, {rejectedDry} rejected as "
            + $"land or shallow, {rejectedUnreachable} unreachable by ship; water depth at the chosen point "
            + $"{(float.IsInfinity(bestTerrainDepth) ? "open sea (no seabed in range)" : $"{bestTerrainDepth:0} m")}, "
            + $"{bestNavigableDistance:0} m from the nearest navigable waypoint.");
        return found;
    }

    private static float GetNearestEnemyDistance(GlobalPosition point, Vector2 mapSize)
    {
        float nearest = float.MaxValue;
        for (int i = 0; i < enemyAnchorScratch.Count; i++)
        {
            GlobalPosition enemy = enemyAnchorScratch[i];
            float dx = point.x - enemy.x;
            float dz = point.z - enemy.z;
            nearest = Mathf.Min(nearest, Mathf.Sqrt(dx * dx + dz * dz));
        }

        if (nearest == float.MaxValue)
        {
            // No enemy anchor at all: rank by distance from the map centre, so the point still ends up at the border.
            float halfWidth = mapSize.x * 0.5f;
            float halfHeight = mapSize.y * 0.5f;
            nearest = Mathf.Sqrt(halfWidth * halfWidth + halfHeight * halfHeight);
        }

        return nearest;
    }

    private static float GetNearestFriendlyAirbaseDistance(FactionHQ hq, GlobalPosition point)
    {
        float nearest = 100000f;
        foreach (Airbase airbase in hq.GetAirbases())
        {
            if (airbase == null || airbase.disabled)
            {
                continue;
            }

            Transform anchor = airbase.center != null ? airbase.center : airbase.transform;
            nearest = Mathf.Min(nearest, FastMath.Distance(point, anchor.GlobalPosition()));
        }

        return nearest;
    }

    private static void CollectEnemyAnchors(FactionHQ hq)
    {
        FactionHQ[] hqs = FactionRegistry.GetSortedHQs();
        for (int i = 0; i < hqs.Length; i++)
        {
            FactionHQ other = hqs[i];
            if (other == null || other.faction == null || ReferenceEquals(other, hq))
            {
                continue;
            }

            bool addedAirbase = false;
            foreach (Airbase airbase in other.GetAirbases())
            {
                if (airbase == null || airbase.disabled)
                {
                    continue;
                }

                Transform anchor = airbase.center != null ? airbase.center : airbase.transform;
                enemyAnchorScratch.Add(anchor.GlobalPosition());
                addedAirbase = true;
            }

            if (addedAirbase || other.factionUnits == null)
            {
                continue;
            }

            for (int u = 0; u < other.factionUnits.Count && enemyAnchorScratch.Count < 256; u++)
            {
                if (other.factionUnits[u].TryGetUnit(out Unit unit) && unit != null && !unit.disabled)
                {
                    enemyAnchorScratch.Add(unit.transform.GlobalPosition());
                }
            }
        }
    }

    /// <summary>Server tick: starts queued launches as soon as the cap, spawn point and reserve allow them.</summary>
    internal static void Tick()
    {
        ProcessPendingMoves();
        ProcessLaunchWatches();

        if (queuedLaunches.Count == 0)
        {
            DropSpawnPointCacheIfMapChanged();
            return;
        }

        for (int i = queuedLaunches.Count - 1; i >= 0; i--)
        {
            QueuedLaunch entry = queuedLaunches[i];
            if (entry.Hq == null || entry.Hq.faction == null || entry.Count <= 0)
            {
                queuedLaunches.RemoveAt(i);
                continue;
            }

            if (!CommanderStateService.TryGetState(entry.Hq, out CommanderState state))
            {
                continue;
            }

            if (CommanderReserveService.CountOf(state, entry.Key) <= 0)
            {
                queuedLaunches.RemoveAt(i);
                SetStatus("A queued ship launch was dropped: the ship is no longer in the naval reserve.");
                continue;
            }

            if (!CommanderGameAccess.TryResolveShipDefinition(entry.Key, out ShipDefinition definition))
            {
                queuedLaunches.RemoveAt(i);
                continue;
            }

            if (!CommanderCapService.CanAddFieldUnit(state, out _))
            {
                continue;
            }

            if (!TryLaunchImmediate(entry.Hq, state, entry.Key, definition, entry.RallyPoint, out _))
            {
                continue;
            }

            entry.Count--;
            if (entry.Count <= 0)
            {
                queuedLaunches.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// Server: launch one ship from the naval reserve at a water rally point (D9). Input the player can fix (no
    /// navigable water near the point, unknown ship, no sea spawn point on this map) is refused; temporary blockers
    /// (field cap, occupied spawn point) are queued instead of refused (U17 cornerstone) and retried every tick.
    /// </summary>
    internal static bool TryLaunch(FactionHQ hq, string key, GlobalPosition requestedRally, out string error)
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

        if (!CommanderGameAccess.TryResolveShipDefinition(key, out ShipDefinition definition))
        {
            error = "Unknown ship.";
            return false;
        }

        if (CommanderReserveService.CountOf(state, key) <= CountQueuedLaunches(hq, key))
        {
            error = "That ship is not in the naval reserve.";
            return false;
        }

        // The rally point is where the player wants the ship to sail, so it is snapped to navigable water (the
        // game's own sea-lane network is the water navigation graph - useful here, unrelated to the spawn point).
        RoadNetwork? navigableWater = NetworkSceneSingleton<LevelInfo>.i?.seaLanes;
        if (navigableWater == null
            || !navigableWater.Exists()
            || !navigableWater.TryGetNearestPoint(requestedRally, out GlobalPosition rallyPoint, out _, out _)
            || FastMath.Distance(requestedRally, rallyPoint) > MaximumRallySnapMeters)
        {
            error = "No navigable water is close enough to that rally point. Select open sea.";
            return false;
        }

        rallyPoint = AtSeaLevel(rallyPoint);

        if (!EnsureSeaSpawnPoint(hq, out _))
        {
            error = "This map has no deep water at a map edge to launch ships from.";
            return false;
        }

        Spawner? spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active)
        {
            error = "Ships can only be launched by the host.";
            return false;
        }

        if (TryLaunchImmediate(hq, state, key, definition, rallyPoint, out string attemptError))
        {
            error = string.Empty;
            SetStatus($"{CommanderGameAccess.GetUnitDefinitionLabel(definition)} launched from the sea spawn point.");
            return true;
        }

        if (!IsTemporaryLaunchBlocker(attemptError))
        {
            error = attemptError;
            return false;
        }

        EnqueueLaunch(hq, key, rallyPoint);
        SetStatus($"{CommanderGameAccess.GetUnitDefinitionLabel(definition)} launch queued; it starts as soon as the sea spawn point and cap allow.");
        error = string.Empty;
        return true;
    }

    private static bool IsTemporaryLaunchBlocker(string error)
    {
        return string.Equals(error, LaunchWaitCapError, StringComparison.Ordinal)
            || string.Equals(error, LaunchWaitEntryError, StringComparison.Ordinal);
    }

    private const string LaunchWaitCapError = "field cap full";
    private const string LaunchWaitEntryError = "spawn point busy";

    private static void EnqueueLaunch(FactionHQ hq, string key, GlobalPosition rallyPoint)
    {
        for (int i = 0; i < queuedLaunches.Count; i++)
        {
            QueuedLaunch entry = queuedLaunches[i];
            if (ReferenceEquals(entry.Hq, hq)
                && string.Equals(entry.Key, key, StringComparison.Ordinal)
                && CommanderGameAccess.ApproximatelyEqual(entry.RallyPoint, rallyPoint, 1f))
            {
                entry.Count++;
                return;
            }
        }

        queuedLaunches.Add(new QueuedLaunch
        {
            Hq = hq,
            Key = key,
            RallyPoint = rallyPoint,
            Count = 1,
        });
    }

    private static int CountQueuedLaunches(FactionHQ hq, string key)
    {
        int count = 0;
        for (int i = 0; i < queuedLaunches.Count; i++)
        {
            QueuedLaunch entry = queuedLaunches[i];
            if (ReferenceEquals(entry.Hq, hq) && string.Equals(entry.Key, key, StringComparison.Ordinal))
            {
                count += entry.Count;
            }
        }

        return count;
    }

    private static bool TryLaunchImmediate(
        FactionHQ hq,
        CommanderState state,
        string key,
        ShipDefinition definition,
        GlobalPosition rallyPoint,
        out string error)
    {
        if (!CommanderCapService.CanAddFieldUnit(state, out _))
        {
            error = LaunchWaitCapError;
            return false;
        }

        if (!EnsureSeaSpawnPoint(hq, out GlobalPosition spawnPoint))
        {
            error = LaunchWaitEntryError;
            return false;
        }

        if (!TryFindLaunchPosition(definition, spawnPoint, out GlobalPosition seaPoint, out Quaternion rotation))
        {
            error = LaunchWaitEntryError;
            return false;
        }

        Spawner? spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active)
        {
            error = "Ships can only be launched by the host.";
            return false;
        }

        if (!CommanderReserveService.TryTake(hq, state, key, 1, out float paid, out error))
        {
            return false;
        }

        GlobalPosition spawnPosition = ShipSpawnPosition(definition, seaPoint);
        Ship? ship;
        try
        {
            ship = spawner.SpawnShip(
                definition.unitPrefab,
                spawnPosition,
                rotation,
                hq,
                null,
                1f,
                holdPosition: false);
        }
        catch (Exception exception)
        {
            CommanderPlugin.Log.LogError($"Commander naval launch failed: {exception}");
            CommanderReserveService.TryAdd(hq, state, key, 1, paid, out _);
            error = LaunchWaitEntryError;
            return false;
        }

        if (ship == null)
        {
            CommanderReserveService.TryAdd(hq, state, key, 1, paid, out _);
            error = LaunchWaitEntryError;
            return false;
        }

        CommanderOwnershipService.Register(hq, ship, paid);

        // Spawner.SpawnShip only sets the Transform, never the Rigidbody (Spawner.SpawnVehicle does both with
        // rb.MovePosition/MoveRotation). On the host nothing else repositions the body, so the next physics step
        // writes the body's own position - the prefab's local (0, 0, 0) - back over the Transform: the ship
        // appeared at the floating origin, which is where the camera is, and fell from there (owner bug). The body
        // is therefore placed explicitly, exactly as NuclearOptionSpawnValuesHandler.ApplySpawnValues does when a
        // client receives a spawn.
        PlaceShipBody(ship, spawnPosition, rotation);
        CorrectFloatHeight(ship, definition);
        IssueMoveOrder(ship, rallyPoint);
        GlobalPosition actual = ship.transform.position.ToGlobalPosition();
        Vector3 bodyLocal = ship.rb != null ? ship.rb.position : ship.transform.position;
        CommanderPlugin.Log.LogInfo(
            $"Commander naval launch: {CommanderGameAccess.GetUnitDefinitionLabel(definition)} spawned at "
            + $"({spawnPosition.x:0}, {spawnPosition.y:0.0}, {spawnPosition.z:0}) on the sea surface "
            + $"(float height {definition.spawnOffset.y:0.0} m); the ship reports "
            + $"({actual.x:0}, {actual.y:0.0}, {actual.z:0}) and a pivot "
            + $"{actual.y - (Datum.LocalSeaY + Datum.originPosition.y):0.0} m above the sea; body at local "
            + $"({bodyLocal.x:0}, {bodyLocal.y:0.0}, {bodyLocal.z:0}); sailing to the rally "
            + $"({rallyPoint.x:0}, {rallyPoint.y:0}, {rallyPoint.z:0}).");
        launchWatches.Add(new LaunchWatch
        {
            Ship = ship,
            RequestedGlobal = spawnPosition,
            NextLogAt = Time.unscaledTime + 1.5f,
        });
        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Places the ship's rigidbody at the spawn position. Spawner.SpawnShip only writes the Transform, so the
    /// physics body would stay at the prefab's local origin and overwrite the Transform on the next physics step;
    /// this is the host-side equivalent of <c>NuclearOptionSpawnValuesHandler.ApplySpawnValues</c>.
    /// </summary>
    private static void PlaceShipBody(Ship ship, GlobalPosition spawnPosition, Quaternion rotation)
    {
        Rigidbody? rb = ship.rb;
        if (rb == null)
        {
            return;
        }

        Vector3 localPosition = spawnPosition.ToLocalPosition();
        rb.position = localPosition;
        rb.rotation = rotation;
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
    }

    /// <summary>
    /// Puts a freshly spawned ship's pivot on its float height (sea surface + <c>spawnOffset.y</c>). The spawn
    /// already asks for exactly that; this only corrects a prefab or physics step that moved it, because a pivot
    /// below the surface makes the ship leap out of the water.
    /// </summary>
    private static void CorrectFloatHeight(Ship ship, ShipDefinition definition)
    {
        if (ship == null)
        {
            return;
        }

        float expectedY = Datum.LocalSeaY + (definition != null ? definition.spawnOffset.y : 0f);
        Vector3 position = ship.transform.position;
        float offset = position.y - expectedY;
        if (Mathf.Abs(offset) <= FloatHeightToleranceMeters)
        {
            return;
        }

        position.y = expectedY;
        ship.transform.position = position;
        if (ship.rb != null)
        {
            ship.rb.position = position;
        }

        CommanderPlugin.Log.LogInfo(
            $"Commander naval launch: a ship spawned {offset:0.0} m off its float height; moved onto the waterline.");
    }

    /// <summary>
    /// Sends a launched ship to its rally point. A freshly spawned ship can still be without a usable unit command
    /// for a frame or two; the order is kept and retried instead of dropped, so the ship actually sails to the
    /// target area instead of sitting at the spawn point (owner bug).
    /// </summary>
    private static void IssueMoveOrder(Ship ship, GlobalPosition destination)
    {
        GlobalPosition target = AtSeaLevel(destination);
        if (CommanderGameAccess.TrySetDestination(ship, target))
        {
            return;
        }

        pendingMoves.Add(new PendingMove
        {
            Ship = ship,
            Destination = target,
            ExpiresAt = Time.unscaledTime + MoveOrderRetrySeconds,
        });
    }

    private static void ProcessPendingMoves()
    {
        for (int i = pendingMoves.Count - 1; i >= 0; i--)
        {
            PendingMove move = pendingMoves[i];
            if (move.Ship == null || move.Ship.disabled)
            {
                pendingMoves.RemoveAt(i);
                continue;
            }

            if (CommanderGameAccess.TrySetDestination(move.Ship, move.Destination))
            {
                pendingMoves.RemoveAt(i);
                continue;
            }

            if (Time.unscaledTime < move.ExpiresAt)
            {
                continue;
            }

            pendingMoves.RemoveAt(i);
            CommanderPlugin.Log.LogWarning(
                $"Commander naval launch: no move order could be given to {CommanderGameAccess.GetUnitLabel(move.Ship)}.");
        }
    }

    /// <summary>Diagnostic: logs a launched ship's real position for a few seconds after it appears.</summary>
    private static void ProcessLaunchWatches()
    {
        if (launchWatches.Count == 0)
        {
            return;
        }

        for (int i = launchWatches.Count - 1; i >= 0; i--)
        {
            LaunchWatch watch = launchWatches[i];
            if (watch.Ship == null)
            {
                launchWatches.RemoveAt(i);
                continue;
            }

            if (Time.unscaledTime < watch.NextLogAt)
            {
                continue;
            }

            Vector3 local = watch.Ship.transform.position;
            GlobalPosition actual = local.ToGlobalPosition();
            float heightAboveSea = local.y - Datum.LocalSeaY;
            Rigidbody? body = watch.Ship.rb;
            CommanderPlugin.Log.LogInfo(
                $"Commander naval launch watch: {CommanderGameAccess.GetUnitLabel(watch.Ship)} at global "
                + $"({actual.x:0}, {actual.y:0.0}, {actual.z:0}), local ({local.x:0}, {local.y:0.0}, {local.z:0}), "
                + $"requested ({watch.RequestedGlobal.x:0}, {watch.RequestedGlobal.y:0.0}, {watch.RequestedGlobal.z:0}); "
                + $"pivot {heightAboveSea:0.0} m above the sea, disabled={watch.Ship.disabled}, "
                + $"speed {(body != null ? body.linearVelocity.magnitude : 0f):0.0} m/s, "
                + $"body local ({(body != null ? $"{body.position.x:0}, {body.position.y:0.0}, {body.position.z:0}" : "no rigidbody")}), "
                + $"kinematic={(body != null && body.isKinematic)}.");

            watch.Logged++;
            watch.NextLogAt = Time.unscaledTime + 1.5f;
            if (watch.Logged >= 5 || watch.Ship.disabled)
            {
                launchWatches.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// Finds where the ship enters the water: the sea spawn point itself when it is clear, otherwise the nearest
    /// clear map-edge water candidate on the same edge. Candidates come from our own edge sampling, never from the
    /// game's sea-lane network.
    /// </summary>
    private static bool TryFindLaunchPosition(
        ShipDefinition definition,
        GlobalPosition spawnPoint,
        out GlobalPosition seaPoint,
        out Quaternion rotation)
    {
        seaPoint = spawnPoint;
        rotation = Quaternion.identity;

        LevelInfo? levelInfo = NetworkSceneSingleton<LevelInfo>.i;
        MapSettings? mapSettings = levelInfo?.LoadedMapSettings;
        if (mapSettings == null)
        {
            return false;
        }

        if (launchCandidates.Count == 0)
        {
            CollectSeaSpawnCandidates(mapSettings);
        }

        float halfWidth = mapSettings.MapSize.x * 0.5f;
        float halfHeight = mapSettings.MapSize.y * 0.5f;
        bool spawnPointAtWidthEdge = halfWidth - Mathf.Abs(spawnPoint.x) <= halfHeight - Mathf.Abs(spawnPoint.z);

        for (int i = 0; i < launchCandidates.Count; i++)
        {
            LaunchCandidate candidate = launchCandidates[i];
            candidate.DistanceToSpawnPoint = FastMath.Distance(candidate.SeaPoint, spawnPoint);
            candidate.SameEdge = IsSameEdge(candidate.SeaPoint, spawnPoint, spawnPointAtWidthEdge, halfWidth, halfHeight);
        }

        launchCandidates.Sort(static (left, right) =>
        {
            if (left.SameEdge != right.SameEdge)
            {
                return left.SameEdge ? -1 : 1;
            }

            return left.DistanceToSpawnPoint.CompareTo(right.DistanceToSpawnPoint);
        });

        float requiredDepth = Mathf.Max(MinimumShipDepthMeters, definition.height * 0.2f);
        int rejected = 0;
        Quaternion candidateRotation = Quaternion.identity;
        for (int i = 0; i < launchCandidates.Count; i++)
        {
            LaunchCandidate candidate = launchCandidates[i];
            // Prefer heading inward from the map edge (towards the centre) so the ship is not spawned facing the border.
            Vector3 inward = new(-candidate.SeaPoint.x, 0f, -candidate.SeaPoint.z);
            if (inward.sqrMagnitude < 0.01f)
            {
                inward = Vector3.forward;
            }

            candidateRotation = Quaternion.LookRotation(inward.normalized, Vector3.up);
            if (!IsLaunchableWater(candidate.SeaPoint, requiredDepth, out _, out _)
                || !IsHullAreaClear(definition, candidate.SeaPoint, candidateRotation))
            {
                rejected++;
                continue;
            }

            seaPoint = candidate.SeaPoint;
            rotation = candidateRotation;
            if (rejected > 0)
            {
                CommanderPlugin.Log.LogInfo(
                    $"Commander naval launch: {rejected} map-edge water point{(rejected == 1 ? " was" : "s were")} blocked; "
                    + $"using ({seaPoint.x:0}, {seaPoint.z:0}) {candidate.DistanceToSpawnPoint:0} m from the sea spawn point.");
            }

            return true;
        }

        CommanderPlugin.Log.LogWarning(
            "Commander naval launch: no map-edge water point is clear for this ship right now.");
        return false;
    }

    /// <summary>True when a point sits on the same map border (same axis and sign) as the sea spawn point.</summary>
    private static bool IsSameEdge(
        GlobalPosition point,
        GlobalPosition reference,
        bool referenceAtWidthEdge,
        float halfWidth,
        float halfHeight)
    {
        float pointWidthGap = halfWidth - Mathf.Abs(point.x);
        float pointHeightGap = halfHeight - Mathf.Abs(point.z);
        bool pointAtWidthEdge = pointWidthGap <= pointHeightGap;
        if (pointAtWidthEdge != referenceAtWidthEdge)
        {
            return false;
        }

        return referenceAtWidthEdge
            ? Mathf.Sign(point.x) == Mathf.Sign(reference.x)
            : Mathf.Sign(point.z) == Mathf.Sign(reference.z);
    }

    /// <summary>True when nothing static and no other ship is inside the hull box at this sea point.</summary>
    private static bool IsHullAreaClear(ShipDefinition definition, GlobalPosition seaPoint, Quaternion rotation)
    {
        Vector3 local = AtSeaLevel(seaPoint).ToLocalPosition();
        Vector3 hullCenter = new(local.x, Datum.LocalSeaY + definition.spawnOffset.y, local.z);
        Vector3 halfExtents = new(
            Mathf.Max(20f, definition.width * 0.65f),
            Mathf.Max(8f, definition.height * 0.35f),
            Mathf.Max(30f, definition.length * 0.65f));
        int obstructionMask = PhysicsLayers.StaticsMask | PhysicsLayers.ShipsMask;
        return !Physics.CheckBox(
            hullCenter,
            halfExtents,
            rotation,
            obstructionMask,
            QueryTriggerInteraction.Ignore);
    }
}
