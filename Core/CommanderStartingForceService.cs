using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Spawns the starting force the Commander is given with the grant (D4, D30): one CEV, one flatbed, one
/// <c>6x6_1_AA</c> and one <c>6x6_1_AT</c>, delivered from a friendly depot like any other vehicle.
/// The units are a gift, so their recorded price is 0 and disbanding one refunds nothing (D16). They do count
/// against the field cap and they earn kill income, exactly because the Commander paid for them (D5, D25).
/// Server only; queued once per faction, when its Commander role is first claimed.
/// </summary>
internal static class CommanderStartingForceService
{
    private const float SpawnAttemptIntervalSeconds = 0.5f;
    private const float SpawnDetectRadiusMeters = 200f;
    private const float SpawnDetectTimeoutSeconds = 30f;
    private const float DepotWaitTimeoutSeconds = 120f;

    private sealed class PendingUnit
    {
        internal string Key = string.Empty;
        internal VehicleDefinition? Definition;
        internal VehicleDepot? Depot;
        internal HashSet<uint> KnownUnitIds = new();
        internal bool SpawnRequested;
        internal float RequestedAt;
    }

    private sealed class FactionQueue
    {
        internal readonly Queue<PendingUnit> Units = new();
        internal PendingUnit? InFlight;
        internal float QueuedAt;
    }

    private static readonly Dictionary<FactionHQ, FactionQueue> queues = new();
    private static readonly List<FactionHQ> hqScratch = new();
    private static float nextAttemptAt;
    private static bool loggedMissingDefinition;

    /// <summary>Queues the starting force for a faction. Called when its Commander role is first claimed (D4).</summary>
    internal static void Queue(FactionHQ hq)
    {
        if (hq == null || queues.ContainsKey(hq))
        {
            return;
        }

        var queue = new FactionQueue { QueuedAt = Time.unscaledTime };
        string[] keys = CommanderSettings.StartingForce.Split(',');
        for (int i = 0; i < keys.Length; i++)
        {
            string key = keys[i].Trim();
            if (key.Length == 0)
            {
                continue;
            }

            queue.Units.Enqueue(new PendingUnit { Key = key });
        }

        if (queue.Units.Count == 0)
        {
            return;
        }

        queues[hq] = queue;
    }

    /// <summary>Server tick: pushes the next queued unit out of a friendly depot, one at a time.</summary>
    internal static void Tick()
    {
        if (queues.Count == 0 || Time.unscaledTime < nextAttemptAt)
        {
            return;
        }

        nextAttemptAt = Time.unscaledTime + SpawnAttemptIntervalSeconds;

        hqScratch.Clear();
        hqScratch.AddRange(queues.Keys);
        for (int i = 0; i < hqScratch.Count; i++)
        {
            FactionHQ hq = hqScratch[i];
            if (hq == null || hq.faction == null)
            {
                queues.Remove(hq!);
                continue;
            }

            if (!queues.TryGetValue(hq, out FactionQueue queue))
            {
                continue;
            }

            if (queue.InFlight != null)
            {
                TrackInFlight(hq, queue);
                continue;
            }

            if (queue.Units.Count == 0)
            {
                queues.Remove(hq);
                continue;
            }

            StartNext(hq, queue, queue.Units.Peek());
        }
    }

    private static void StartNext(FactionHQ hq, FactionQueue queue, PendingUnit pending)
    {
        if (pending.Definition == null)
        {
            if (!CommanderGameAccess.TryResolveVehicleDefinition(pending.Key, out VehicleDefinition definition))
            {
                if (!loggedMissingDefinition)
                {
                    loggedMissingDefinition = true;
                    CommanderPlugin.Log.LogWarning($"Starting force unit '{pending.Key}' was not found; skipped.");
                }

                queue.Units.Dequeue();
                return;
            }

            pending.Definition = definition;
        }

        VehicleDepot? depot = FindSpawnDepot(hq);
        if (depot == null)
        {
            if (Time.unscaledTime - queue.QueuedAt > DepotWaitTimeoutSeconds)
            {
                CommanderPlugin.Log.LogWarning("Starting force skipped: the faction has no usable vehicle depot.");
                queue.Units.Clear();
                queues.Remove(hq);
            }

            return;
        }

        pending.Depot = depot;
        pending.KnownUnitIds.Clear();
        Mirage.Collections.SyncList<PersistentID> unitIds = hq.factionUnits;
        for (int i = 0; i < unitIds.Count; i++)
        {
            pending.KnownUnitIds.Add(unitIds[i].Id);
        }

        if (!depot.TrySpawnVehicle(pending.Definition!))
        {
            return;
        }

        pending.SpawnRequested = true;
        pending.RequestedAt = Time.unscaledTime;
        queue.InFlight = pending;
    }

    private static void TrackInFlight(FactionHQ hq, FactionQueue queue)
    {
        PendingUnit pending = queue.InFlight!;
        Unit? spawned = FindNewUnit(hq, pending);
        if (spawned != null)
        {
            CommanderOwnershipService.Register(hq, spawned, 0f);
            CommanderPairedSpawnService.TryPairSpawnedUnit(hq, spawned, null, pending.Depot);
            queue.Units.Dequeue();
            queue.InFlight = null;
            return;
        }

        if (Time.unscaledTime - pending.RequestedAt > SpawnDetectTimeoutSeconds)
        {
            CommanderPlugin.Log.LogWarning($"Starting force unit '{pending.Key}' did not appear; skipped.");
            queue.Units.Dequeue();
            queue.InFlight = null;
        }
    }

    /// <summary>The first unit the depot added since the spawn request that matches what was asked for.</summary>
    private static Unit? FindNewUnit(FactionHQ hq, PendingUnit pending)
    {
        Mirage.Collections.SyncList<PersistentID> unitIds = hq.factionUnits;
        for (int i = 0; i < unitIds.Count; i++)
        {
            uint unitId = unitIds[i].Id;
            if (pending.KnownUnitIds.Contains(unitId))
            {
                continue;
            }

            if (!unitIds[i].TryGetUnit(out Unit unit) || unit == null || unit.disabled)
            {
                continue;
            }

            if (!MatchesDefinition(unit, pending))
            {
                continue;
            }

            return unit;
        }

        return null;
    }

    private static bool MatchesDefinition(Unit unit, PendingUnit pending)
    {
        if (pending.Definition != null && ReferenceEquals(unit.definition, pending.Definition))
        {
            return true;
        }

        if (pending.Depot != null)
        {
            Vector3 spawnPosition = CommanderGameAccess.GetDepotSpawnPosition(pending.Depot);
            if (CommanderGameAccess.HorizontalDistance(unit.transform.position, spawnPosition) > SpawnDetectRadiusMeters)
            {
                return false;
            }
        }

        return string.Equals(
            CommanderGameAccess.GetDefinitionKey(unit.definition),
            pending.Key,
            System.StringComparison.Ordinal);
    }

    /// <summary>
    /// The friendly vehicle depot the starting force would spawn from (first friendly, usable depot). Also used by
    /// the camera to focus the player's first view on the depot and their starting vehicles.
    /// </summary>
    internal static VehicleDepot? FindSpawnDepot(FactionHQ hq)
    {
        VehicleDepot[] depots = Object.FindObjectsByType<VehicleDepot>(FindObjectsSortMode.None);
        for (int i = 0; i < depots.Length; i++)
        {
            VehicleDepot depot = depots[i];
            if (depot == null || depot.Disabled)
            {
                continue;
            }

            Unit? owner = CommanderGameAccess.GetDepotOwner(depot);
            if (owner != null && CommanderGameAccess.IsFriendlyUnit(owner, hq))
            {
                return depot;
            }
        }

        return null;
    }

    internal static void ResetSession()
    {
        queues.Clear();
        hqScratch.Clear();
        nextAttemptAt = 0f;
        loggedMissingDefinition = false;
    }
}
