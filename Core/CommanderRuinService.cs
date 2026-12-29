using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Remembers the Commander's own buildings that were destroyed, so a builder right-clicked on the wreck can be
/// ordered to rebuild the same structure in the same place (M11-U, owner request: "when the player right clicks
/// with a builder onto a destroyed structure make it a repair command to rebuild that structure").
///
/// <para>The base game leaves nothing on a destroyed building but a mesh wreck: the <see cref="Building"/> unit is
/// disabled and its id stops being a unit at all, so the wreck cannot name itself. The ruin list is therefore
/// derived on <b>every peer</b> from the synced <see cref="CommanderState.OwnedBuildings"/> list and the
/// <see cref="CommanderState.Factories"/> product keys: a building is watched while it stands (its position, yaw and
/// product cached every half second) and when its entry disappears from that list its last known state becomes a
/// ruin. Host and client derive the same ruins without a wire change (D2), and only the Commander's own buildings
/// are tracked - a mission building is not his to rebuild.</para>
///
/// <para>Local read model only: the order itself is a normal build order (charged at full price again, D16: a
/// destroyed building refunds nothing) sent as an intent, so the server still validates everything.</para>
/// </summary>
internal static class CommanderRuinService
{
    private const float TickIntervalSeconds = 0.5f;

    /// <summary>Ruins kept per session; older ones drop off first.</summary>
    private const int MaxRuins = 64;

    /// <summary>How close to a ruin the click has to land, outside its own footprint, to count as clicking the ruin.</summary>
    private const float RuinClickMarginMeters = 12f;

    /// <summary>Two ruins of the same building closer than this are the same ruin (rebuilt and destroyed again).</summary>
    private const float DuplicateRadiusMeters = 15f;

    /// <summary>One destroyed Commander building, with everything a rebuild order needs.</summary>
    internal struct Ruin
    {
        internal string BuildingKey;
        internal string ProductKey;
        internal GlobalPosition Position;
        internal float Yaw;
    }

    private sealed class WatchedBuilding
    {
        internal string BuildingKey = string.Empty;
        internal string ProductKey = string.Empty;
        internal GlobalPosition Position;
        internal float Yaw;
    }

    private static readonly List<Ruin> ruins = new();
    private static readonly Dictionary<uint, WatchedBuilding> watched = new();
    private static readonly List<uint> goneScratch = new();
    private static float nextTickAt;

    /// <summary>
    /// Client/server tick: caches the position, yaw and product of every standing Commander building and turns the
    /// ones that disappeared into ruins. Throttled, because a building does not move and the state changes rarely.
    /// </summary>
    internal static void Tick()
    {
        if (Time.unscaledTime < nextTickAt)
        {
            return;
        }

        nextTickAt = Time.unscaledTime + TickIntervalSeconds;

        CommanderState? state = CommanderStateService.LocalState;
        if (state == null)
        {
            watched.Clear();
            return;
        }

        for (int i = 0; i < state.OwnedBuildings.Count; i++)
        {
            CommanderOwnedBuildingEntry entry = state.OwnedBuildings[i];
            uint buildingId = entry.BuildingId;
            if (buildingId == 0u)
            {
                continue;
            }

            if (!new PersistentID { Id = buildingId }.TryGetUnit(out Unit unit) || unit == null || unit.disabled)
            {
                continue;
            }

            if (!watched.TryGetValue(buildingId, out WatchedBuilding? building))
            {
                building = new WatchedBuilding();
                watched[buildingId] = building;
            }

            building.BuildingKey = entry.Definition;
            building.ProductKey = ProductKeyFor(state, buildingId);
            building.Position = unit.transform.GlobalPosition();
            building.Yaw = unit.transform.eulerAngles.y;
        }

        goneScratch.Clear();
        foreach (KeyValuePair<uint, WatchedBuilding> pair in watched)
        {
            if (!IsStillOwned(state, pair.Key))
            {
                goneScratch.Add(pair.Key);
            }
        }

        for (int i = 0; i < goneScratch.Count; i++)
        {
            uint buildingId = goneScratch[i];
            WatchedBuilding building = watched[buildingId];
            watched.Remove(buildingId);
            if (IsGone(buildingId))
            {
                Remember(building);
            }
        }
    }

    /// <summary>
    /// The ruin under a clicked world point, if any: the footprint of a remembered ruin (plus a small margin)
    /// contains it. Returns false when the point is open ground.
    /// </summary>
    internal static bool TryGetRuinAt(Vector3 localPoint, out Ruin ruin)
    {
        ruin = default;
        for (int i = ruins.Count - 1; i >= 0; i--)
        {
            Ruin candidate = ruins[i];
            Vector3 centre = candidate.Position.ToLocalPosition();
            if (CommanderConstructionService.ContainsFootprintPoint(
                    centre,
                    candidate.Yaw,
                    candidate.BuildingKey,
                    localPoint,
                    RuinClickMarginMeters))
            {
                ruin = candidate;
                return true;
            }
        }

        return false;
    }

    internal static void ResetSession()
    {
        ruins.Clear();
        watched.Clear();
        goneScratch.Clear();
        nextTickAt = 0f;
    }

    /// <summary>Records a ruin, folding a repeated loss of the same building in the same place into the old entry.</summary>
    private static void Remember(WatchedBuilding building)
    {
        if (string.IsNullOrEmpty(building.BuildingKey))
        {
            return;
        }

        Vector3 position = building.Position.ToLocalPosition();
        for (int i = ruins.Count - 1; i >= 0; i--)
        {
            Ruin existing = ruins[i];
            if (string.Equals(existing.BuildingKey, building.BuildingKey, System.StringComparison.Ordinal)
                && CommanderGameAccess.HorizontalDistance(existing.Position.ToLocalPosition(), position) <= DuplicateRadiusMeters)
            {
                ruins[i] = ToRuin(building);
                return;
            }
        }

        ruins.Add(ToRuin(building));
        while (ruins.Count > MaxRuins)
        {
            ruins.RemoveAt(0);
        }
    }

    private static Ruin ToRuin(WatchedBuilding building)
    {
        return new Ruin
        {
            BuildingKey = building.BuildingKey,
            ProductKey = building.ProductKey,
            Position = building.Position,
            Yaw = building.Yaw,
        };
    }

    /// <summary>
    /// True when the building is really destroyed. An entry that leaves the synced list while its building still
    /// stands (a release, a session oddity) is not a ruin: only a gone unit counts.
    /// </summary>
    private static bool IsGone(uint buildingId)
    {
        return !new PersistentID { Id = buildingId }.TryGetUnit(out Unit unit) || unit == null || unit.disabled;
    }

    private static bool IsStillOwned(CommanderState state, uint buildingId)
    {
        for (int i = 0; i < state.OwnedBuildings.Count; i++)
        {
            if (state.OwnedBuildings[i].BuildingId == buildingId)
            {
                return true;
            }
        }

        return false;
    }

    private static string ProductKeyFor(CommanderState state, uint buildingId)
    {
        for (int i = 0; i < state.Factories.Count; i++)
        {
            if (state.Factories[i].FactoryId == buildingId)
            {
                return state.Factories[i].ProductKey;
            }
        }

        return string.Empty;
    }
}
