using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The depot side of the pipeline (D25): a vehicle depot only ever takes a unit out of the Commander reserve.
/// No price is shown, no money changes hands here - the cash was spent when the unit was produced (M5) and the
/// reserve entry carries the price paid so a later disband can refund half of it (D35).
/// Spawning goes through <see cref="VehicleDepot.TrySpawnVehicle"/>, the same call the base game uses, so the
/// depot's own cooldown, rails and exit behaviour apply unchanged. The new unit is found and registered as
/// Commander-owned once the game has actually spawned it, exactly like the starting force (see
/// <see cref="CommanderStartingForceService"/>), so a unit that fails to appear never consumes a reserve entry.
/// Server only.
/// </summary>
internal static class CommanderDepotService
{
    private const float SpawnDetectRadiusMeters = 110f;
    private const float SpawnDetectTimeoutSeconds = 20f;
    private const float TickIntervalSeconds = 0.25f;

    private static readonly System.Reflection.FieldInfo? DepotSpawnCooldownField =
        HarmonyLib.AccessTools.Field(typeof(VehicleDepot), "spawnCooldown");

    private sealed class PendingDispense
    {
        internal FactionHQ? Hq;
        internal VehicleDepot? Depot;
        internal VehicleDefinition? Definition;
        internal string Key = string.Empty;
        internal float Paid;
        internal HashSet<uint> KnownUnitIds = new();
        internal float RequestedAt;

        /// <summary>Warheads this dispense will consume from the airbase in range; 0 for anything but a nuke launcher (D31).</summary>
        internal int Warheads;
        internal Airbase? WarheadSource;

        /// <summary>Quick reinforce (UI-3): where the freshly dispensed unit is sent once it appears.</summary>
        internal bool HasDestination;
        internal GlobalPosition Destination;
    }

    private sealed class QueuedDispense
    {
        internal FactionHQ? Hq;
        internal uint DepotOwnerUnitId;
        internal string Key = string.Empty;
        internal int Count;
        internal bool HasDestination;
        internal GlobalPosition Destination;
    }

    private static readonly List<PendingDispense> pending = new();
    private static readonly List<QueuedDispense> queued = new();
    private static readonly HashSet<VehicleDepot> shortenedCooldown = new();
    private static readonly List<uint> idScratch = new();
    private static float nextTickAt;
    private static float statusUntil;
    private static string statusText = string.Empty;

    /// <summary>Short feedback line for the temporary harness; empty when nothing recent happened.</summary>
    internal static string StatusText => Time.unscaledTime <= statusUntil ? statusText : string.Empty;

    /// <summary>
    /// The friendly depot whose owner unit has this persistent id, or null. Lets a client name the depot it means
    /// without the server having to guess (see <see cref="CommanderIntentKind.Dispense"/>).
    /// </summary>
    internal static VehicleDepot? FindFriendlyDepotByOwnerId(FactionHQ hq, uint ownerUnitId)
    {
        if (hq == null || ownerUnitId == 0u)
        {
            return null;
        }

        VehicleDepot[] depots = Object.FindObjectsByType<VehicleDepot>(FindObjectsSortMode.None);
        for (int i = 0; i < depots.Length; i++)
        {
            VehicleDepot depot = depots[i];
            if (depot == null || depot.Disabled)
            {
                continue;
            }

            Unit? owner = CommanderGameAccess.GetDepotOwner(depot);
            if (owner == null || !CommanderGameAccess.IsFriendlyUnit(owner, hq))
            {
                continue;
            }

            if (owner.persistentID.Id == ownerUnitId)
            {
                return depot;
            }
        }

        return null;
    }

    /// <summary>Any usable friendly depot, for callers that do not name one. Prefers the closest to the map middle.</summary>
    internal static VehicleDepot? FindAnyFriendlyDepot(FactionHQ hq)
    {
        return CommanderDisbandService.FindNearestFriendlyDepot(hq, Vector3.zero);
    }

    /// <summary>
    /// Server: take one unit of a definition out of the reserve and dispense it at a depot. If that depot is still
    /// dispensing a previous unit (or already has a queue), the request is queued and dispensed when the depot is
    /// free; the depot card shows the queue count and right-click clears it.
    /// </summary>
    internal static bool TryDispense(FactionHQ hq, VehicleDepot depot, string key, out string error)
    {
        return TryDispense(hq, depot, key, default, false, out error);
    }

    /// <summary>
    /// Server: quick reinforce (UI-3) - dispense a reserve unit at the friendly depot nearest the clicked point and
    /// drive the spawned unit there. It is the same dispense plus a move order, so the caps, warhead rule and
    /// reserve bookkeeping are unchanged.
    /// </summary>
    internal static bool TryQuickReinforce(FactionHQ hq, string key, GlobalPosition destination, out string error)
    {
        if (hq == null)
        {
            error = "No faction.";
            return false;
        }

        VehicleDepot? depot = CommanderDisbandService.FindNearestFriendlyDepot(hq, destination.ToLocalPosition());
        if (depot == null)
        {
            error = "No friendly depot to dispense at.";
            return false;
        }

        if (!TryDispense(hq, depot, key, destination, true, out error))
        {
            return false;
        }

        string label = CommanderGameAccess.TryResolveVehicleDefinition(key, out VehicleDefinition definition)
            ? CommanderGameAccess.GetVehicleLabel(definition)
            : key;
        bool wasQueued = HasQueuedFor(hq, DepotOwnerId(depot));
        SetStatus(wasQueued
            ? $"{label} queued for reinforcement; it starts as soon as the depot can spawn."
            : $"{label} is being dispensed and drives to the target under a FAST ATTACK order.");
        return true;
    }

    private static bool TryDispense(
        FactionHQ hq,
        VehicleDepot depot,
        string key,
        GlobalPosition destination,
        bool hasDestination,
        out string error)
    {
        if (hq == null || depot == null)
        {
            error = "No depot available.";
            return false;
        }

        if (depot.Disabled)
        {
            error = "That depot is disabled.";
            return false;
        }

        if (!CommanderStateService.TryGetState(hq, out CommanderState state))
        {
            error = "No Commander state.";
            return false;
        }

        if (CommanderReserveService.CountOf(state, key) <= 0)
        {
            error = "That unit is not in the reserve.";
            return false;
        }

        if (!CommanderGameAccess.TryResolveVehicleDefinition(key, out VehicleDefinition definition))
        {
            error = CommanderGameAccess.TryResolveShipDefinition(key, out _)
                ? "Ships are launched from the naval panel, not dispensed at a land depot."
                : "Unknown vehicle.";
            return false;
        }

        if (HasPendingFor(hq, depot) || HasQueuedFor(hq, DepotOwnerId(depot)))
        {
            return EnqueueDispense(hq, state, depot, key, destination, hasDestination, out error);
        }

        if (TryDispenseNow(hq, state, depot, key, definition, destination, hasDestination, out error))
        {
            return true;
        }

        // Cornerstone (U17): a spawn that cannot happen right now is queued, never refused. That covers a busy
        // depot, depot cooldown, the field cap and a missing warhead source; it runs when the condition clears.
        return EnqueueDispense(hq, state, depot, key, destination, hasDestination, out error);
    }

    private const string SpawnBusyError = "The depot cannot spawn right now.";

    private static bool EnqueueDispense(
        FactionHQ hq,
        CommanderState state,
        VehicleDepot depot,
        string key,
        GlobalPosition destination,
        bool hasDestination,
        out string error)
    {
        int queuedForUnit = CountQueued(hq, key);
        if (CommanderReserveService.CountOf(state, key) <= queuedForUnit)
        {
            error = "Not enough of that unit in the reserve.";
            return false;
        }

        uint depotId = DepotOwnerId(depot);
        QueuedDispense? existing = null;
        for (int i = 0; i < queued.Count; i++)
        {
            QueuedDispense candidate = queued[i];
            if (ReferenceEquals(candidate.Hq, hq)
                && candidate.DepotOwnerUnitId == depotId
                && string.Equals(candidate.Key, key, System.StringComparison.Ordinal)
                && candidate.HasDestination == hasDestination
                && (!hasDestination || CommanderGameAccess.ApproximatelyEqual(candidate.Destination, destination, 1f)))
            {
                existing = candidate;
                break;
            }
        }

        if (existing != null)
        {
            existing.Count++;
        }
        else
        {
            queued.Add(new QueuedDispense
            {
                Hq = hq,
                DepotOwnerUnitId = depotId,
                Key = key,
                Count = 1,
                HasDestination = hasDestination,
                Destination = destination,
            });
        }

        SyncQueues(hq, state);
        string label = CommanderGameAccess.TryResolveVehicleDefinition(key, out VehicleDefinition definition)
            ? CommanderGameAccess.GetVehicleLabel(definition)
            : key;
        SetStatus(hasDestination
            ? $"{label} queued for reinforcement once the depot is free."
            : $"{label} queued for dispensing.");
        error = string.Empty;
        return true;
    }

    /// <summary>Server: clear the queued dispenses of one definition at one depot (right-click on the card).</summary>
    internal static bool TryClearQueue(FactionHQ hq, string key, uint depotOwnerUnitId, out string error)
    {
        bool removed = false;
        for (int i = queued.Count - 1; i >= 0; i--)
        {
            QueuedDispense entry = queued[i];
            if (ReferenceEquals(entry.Hq, hq)
                && entry.DepotOwnerUnitId == depotOwnerUnitId
                && string.Equals(entry.Key, key, System.StringComparison.Ordinal))
            {
                queued.RemoveAt(i);
                removed = true;
            }
        }

        if (CommanderStateService.TryGetState(hq, out CommanderState state))
        {
            SyncQueues(hq, state);
        }

        if (!removed)
        {
            error = "That queue is already empty.";
            return false;
        }

        SetStatus("Dispense queue cleared.");
        error = string.Empty;
        return true;
    }

    private static bool TryDispenseNow(
        FactionHQ hq,
        CommanderState state,
        VehicleDepot depot,
        string key,
        VehicleDefinition definition,
        GlobalPosition destination,
        bool hasDestination,
        out string error)
    {
        if (CommanderReserveService.CountOf(state, key) <= 0)
        {
            error = "That unit is not in the reserve.";
            return false;
        }

        if (!CommanderCapService.CanAddFieldUnit(state, out error))
        {
            return false;
        }

        if (HasPendingFor(hq, depot))
        {
            error = SpawnBusyError;
            return false;
        }

        ShortenDepotCooldown(depot);

        // D31: a nuclear launcher may only be dispensed from a depot inside the radius of a friendly airbase that
        // has the warheads it needs. The warheads are taken when the launcher actually appears, not before.
        int warheads = CommanderFactoryCatalog.GetNuclearWarheadCost(definition);
        Airbase? warheadSource = null;
        if (warheads > 0)
        {
            if (!TryFindWarheadSource(hq, depot, warheads, out warheadSource))
            {
                error = $"A nuclear launcher needs {warheads} warhead(s) in an airbase in range of this depot.";
                return false;
            }
        }

        if (!CommanderReserveService.TryTake(hq, state, key, 1, out float paid, out error))
        {
            return false;
        }

        var request = new PendingDispense
        {
            Hq = hq,
            Depot = depot,
            Definition = definition,
            Key = key,
            Paid = paid,
            RequestedAt = Time.unscaledTime,
            Warheads = warheads,
            WarheadSource = warheadSource,
            HasDestination = hasDestination,
            Destination = destination,
        };

        // The snapshot has to be taken *before* the spawn: VehicleDepot.TrySpawnVehicle calls Spawner.SpawnVehicle
        // synchronously, so the new unit is already in the faction list when the call returns. Taken afterwards the
        // snapshot contained the new unit itself, FindNewUnit never recognised it, the registration never ran (the
        // unit stayed friendly blue instead of Commander purple) and the dispense timed out and handed the reserve
        // entry back on top (owner bug).
        SnapshotUnitIds(hq, request.KnownUnitIds);

        if (!depot.TrySpawnVehicle(definition))
        {
            // Put the unit back: the depot's cooldown or a blocked spawn must not cost the Commander a unit.
            CommanderReserveService.TryAdd(hq, state, key, 1, paid, out _);
            error = SpawnBusyError;
            return false;
        }

        pending.Add(request);
        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Server tick: watches for units that were actually spawned, registers them as Commander-owned, and starts
    /// the next queued dispense for every depot that has no spawn in flight.
    /// </summary>
    internal static void Tick()
    {
        if ((pending.Count == 0 && queued.Count == 0) || Time.unscaledTime < nextTickAt)
        {
            return;
        }

        nextTickAt = Time.unscaledTime + TickIntervalSeconds;

        for (int i = pending.Count - 1; i >= 0; i--)
        {
            PendingDispense request = pending[i];
            if (request.Hq == null || request.Depot == null)
            {
                pending.RemoveAt(i);
                continue;
            }

            Unit? spawned = FindNewUnit(request);
            if (spawned != null)
            {
                CommanderOwnershipService.Register(request.Hq!, spawned, request.Paid);

                // The launcher exists now, so the warheads it carries are spent (D31).
                if (request.Warheads > 0 && request.WarheadSource != null)
                {
                    int available = request.WarheadSource.GetWarheads();
                    request.WarheadSource.RemoveWarheads(Mathf.Min(available, request.Warheads));
                }

                // Paired spawn (M15, D53): a trailer or container arrives already on its hauler (towed / carried),
                // and the hauler is the one that drives the pair to the destination (or clear of the apron) - so the
                // payload must not get an order of its own, it is not in the world until it is unloaded.
                bool paired = CommanderPairedSpawnService.TryPairSpawnedUnit(
                    request.Hq,
                    spawned,
                    request.HasDestination ? request.Destination : (GlobalPosition?)null,
                    request.Depot);

                if (request.HasDestination && !paired)
                {
                    IssueReinforceOrder(request.Hq!, spawned, request.Destination);
                }

                pending.RemoveAt(i);
                continue;
            }

            if (Time.unscaledTime - request.RequestedAt > SpawnDetectTimeoutSeconds)
            {
                // The depot accepted the request but nothing appeared: give the unit back rather than lose it.
                if (CommanderStateService.TryGetState(request.Hq!, out CommanderState state))
                {
                    CommanderReserveService.TryAdd(request.Hq!, state, request.Key, 1, request.Paid, out _);
                }

                pending.RemoveAt(i);
            }
        }

        ProcessQueues();
    }

    /// <summary>
    /// Sends a freshly dispensed reinforcement to its target point under a FAST ATTACK order (owner request after
    /// M11-Q): it travels by the base game's road network and stops to fight whatever it meets on the way, instead
    /// of driving across country on a bare destination. The order goes through the normal order queue, so it gets
    /// the same markers, the same synced state and the same STOP/next-order handling as a hand-issued one. A unit
    /// the queue will not take (no unit command yet, a hauler the mobile-emplacement service has reserved) falls
    /// back to the plain destination so a reinforce never strands its unit at the depot.
    /// </summary>
    private static void IssueReinforceOrder(FactionHQ hq, Unit spawned, GlobalPosition destination)
    {
        CommanderGameAccess.SetUnitHoldPosition(spawned, false);

        uint unitId = spawned.persistentID.Id;
        if (unitId != 0u
            && CommanderOrderQueueService.TryQueueOrders(
                hq,
                new[] { unitId },
                CommanderOrderKind.FastAttack,
                destination,
                hasGroundDestination: true,
                default,
                hasWaterDestination: false,
                0f,
                append: false,
                0u,
                out _))
        {
            return;
        }

        CommanderGameAccess.TrySetDestination(spawned, destination);
    }

    /// <summary>Starts the next queued dispense for each depot with nothing in flight and reserve stock left.</summary>
    private static void ProcessQueues()
    {
        for (int i = queued.Count - 1; i >= 0; i--)
        {
            QueuedDispense entry = queued[i];
            if (entry.Hq == null || entry.Hq.faction == null || entry.Count <= 0)
            {
                queued.RemoveAt(i);
                continue;
            }

            VehicleDepot? depot = FindFriendlyDepotByOwnerId(entry.Hq, entry.DepotOwnerUnitId);
            if (depot == null || depot.Disabled)
            {
                queued.RemoveAt(i);
                if (CommanderStateService.TryGetState(entry.Hq, out CommanderState removedState))
                {
                    SyncQueues(entry.Hq, removedState);
                }

                continue;
            }

            if (HasPendingFor(entry.Hq, depot))
            {
                continue;
            }

            if (!CommanderStateService.TryGetState(entry.Hq, out CommanderState state))
            {
                continue;
            }

            if (!CommanderGameAccess.TryResolveVehicleDefinition(entry.Key, out VehicleDefinition definition)
                || CommanderReserveService.CountOf(state, entry.Key) <= 0)
            {
                queued.RemoveAt(i);
                SyncQueues(entry.Hq, state);
                continue;
            }

            if (!TryDispenseNow(
                    entry.Hq,
                    state,
                    depot,
                    entry.Key,
                    definition,
                    entry.Destination,
                    entry.HasDestination,
                    out _))
            {
                continue;
            }

            entry.Count--;
            if (entry.Count <= 0)
            {
                queued.RemoveAt(i);
            }

            SyncQueues(entry.Hq, state);
        }
    }

    internal static void ResetSession()
    {
        pending.Clear();
        queued.Clear();
        idScratch.Clear();
        shortenedCooldown.Clear();
        nextTickAt = 0f;
        statusUntil = 0f;
        statusText = string.Empty;
    }

    /// <summary>Sets the shared status line the temporary harness displays.</summary>
    internal static void SetStatus(string? text)
    {
        statusText = text ?? string.Empty;
        statusUntil = Time.unscaledTime + 4f;
    }

    /// <summary>
    /// The friendly airbase whose radius contains this depot and that holds at least the warheads a nuclear launcher
    /// needs (D31). The same "inside the airbase radius" rule the base game applies when it loads nuclear rounds.
    /// </summary>
    private static bool TryFindWarheadSource(FactionHQ hq, VehicleDepot depot, int warheads, out Airbase? airbase)
    {
        airbase = null;
        Vector3 local = CommanderGameAccess.GetDepotSpawnPosition(depot);
        if (!hq.AnyNearAirbase(local, out Airbase nearest) || nearest == null)
        {
            return false;
        }

        if (nearest.GetWarheads() < warheads)
        {
            return false;
        }

        airbase = nearest;
        return true;
    }

    /// <summary>
    /// The base game's per-depot <c>spawnCooldown</c> is longer than the Commander pipeline needs (a dispense is a
    /// deliberate action, not a trickle), so it is halved once per depot - and only once, so repeated dispenses do
    /// not shrink it to nothing. Reflected because the field is private serialized; the value is logged once.
    /// </summary>
    private static void ShortenDepotCooldown(VehicleDepot depot)
    {
        if (depot == null || !shortenedCooldown.Add(depot))
        {
            return;
        }

        if (DepotSpawnCooldownField?.GetValue(depot) is not float cooldown || cooldown <= 0.01f)
        {
            return;
        }

        float halved = cooldown * 0.5f;
        DepotSpawnCooldownField!.SetValue(depot, halved);
        CommanderPlugin.Log.LogInfo($"Commander dispense: depot spawn cooldown {cooldown:0.##}s -> {halved:0.##}s.");
    }

    private static void SyncQueues(FactionHQ hq, CommanderState state)
    {
        state.DispenseQueues.Clear();
        for (int i = 0; i < queued.Count; i++)
        {
            QueuedDispense entry = queued[i];
            if (!ReferenceEquals(entry.Hq, hq) || entry.Count <= 0)
            {
                continue;
            }

            bool merged = false;
            for (int j = 0; j < state.DispenseQueues.Count; j++)
            {
                CommanderDispenseQueueEntry existing = state.DispenseQueues[j];
                if (existing.DepotOwnerUnitId == entry.DepotOwnerUnitId
                    && string.Equals(existing.Definition, entry.Key, System.StringComparison.Ordinal))
                {
                    existing.Count += entry.Count;
                    state.DispenseQueues[j] = existing;
                    merged = true;
                    break;
                }
            }

            if (!merged)
            {
                state.DispenseQueues.Add(new CommanderDispenseQueueEntry
                {
                    DepotOwnerUnitId = entry.DepotOwnerUnitId,
                    Definition = entry.Key,
                    Count = entry.Count,
                });
            }
        }

        state.Revision++;
        CommanderStateService.NotifyChanged(hq);
    }

    private static uint DepotOwnerId(VehicleDepot depot)
    {
        Unit? owner = CommanderGameAccess.GetDepotOwner(depot);
        return owner != null ? owner.persistentID.Id : 0u;
    }

    private static bool HasQueuedFor(FactionHQ hq, uint depotOwnerUnitId)
    {
        for (int i = 0; i < queued.Count; i++)
        {
            QueuedDispense entry = queued[i];
            if (ReferenceEquals(entry.Hq, hq)
                && entry.DepotOwnerUnitId == depotOwnerUnitId
                && entry.Count > 0)
            {
                return true;
            }
        }

        return false;
    }

    private static int CountQueued(FactionHQ hq, string key)
    {
        int count = 0;
        for (int i = 0; i < queued.Count; i++)
        {
            QueuedDispense entry = queued[i];
            if (ReferenceEquals(entry.Hq, hq)
                && string.Equals(entry.Key, key, System.StringComparison.Ordinal))
            {
                count += entry.Count;
            }
        }

        return count;
    }

    private static bool HasPendingFor(FactionHQ hq, VehicleDepot depot)
    {
        for (int i = 0; i < pending.Count; i++)
        {
            if (ReferenceEquals(pending[i].Hq, hq) && ReferenceEquals(pending[i].Depot, depot))
            {
                return true;
            }
        }

        return false;
    }

    private static void SnapshotUnitIds(FactionHQ hq, HashSet<uint> into)
    {
        into.Clear();
        Mirage.Collections.SyncList<PersistentID> unitIds = hq.factionUnits;
        for (int i = 0; i < unitIds.Count; i++)
        {
            into.Add(unitIds[i].Id);
        }
    }

    private static Unit? FindNewUnit(PendingDispense request)
    {
        FactionHQ hq = request.Hq!;
        Mirage.Collections.SyncList<PersistentID> unitIds = hq.factionUnits;
        Vector3 depotPosition = CommanderGameAccess.GetDepotSpawnPosition(request.Depot!);

        for (int i = 0; i < unitIds.Count; i++)
        {
            uint unitId = unitIds[i].Id;
            if (request.KnownUnitIds.Contains(unitId) || !unitIds[i].TryGetUnit(out Unit unit) || unit == null || unit.disabled)
            {
                continue;
            }

            if (request.Definition != null && ReferenceEquals(unit.definition, request.Definition))
            {
                return unit;
            }

            if (CommanderGameAccess.HorizontalDistance(unit.transform.position, depotPosition) > SpawnDetectRadiusMeters)
            {
                continue;
            }

            if (string.Equals(
                    CommanderGameAccess.GetDefinitionKey(unit.definition),
                    request.Key,
                    System.StringComparison.Ordinal))
            {
                return unit;
            }

            // A freshly network-spawned prefab can expose no definition for the first frame or two (notably the
            // T9K41 Boltstrike and depot-spawned MBTs): match by unit name/code or accept any new unit near the
            // depot, since only one dispense per depot is pending and it just spawned there.
            if (unit.definition == null
                || MatchesRequestName(unit, request)
                || IsWithinDepotSpawnRadius(unit, depotPosition))
            {
                return unit;
            }
        }

        return null;
    }

    private static bool IsWithinDepotSpawnRadius(Unit unit, Vector3 depotPosition)
    {
        return CommanderGameAccess.HorizontalDistance(unit.transform.position, depotPosition) <= SpawnDetectRadiusMeters;
    }

    private static bool MatchesRequestName(Unit unit, PendingDispense request)
    {
        if (request.Definition == null)
        {
            return false;
        }

        string unitName = unit.unitName ?? string.Empty;
        string definitionName = request.Definition.unitName ?? string.Empty;
        if (definitionName.Length > 0 && string.Equals(unitName, definitionName, System.StringComparison.Ordinal))
        {
            return true;
        }

        string unitCode = unit.definition?.code ?? string.Empty;
        string definitionCode = request.Definition.code ?? string.Empty;
        return definitionCode.Length > 0 && string.Equals(unitCode, definitionCode, System.StringComparison.Ordinal);
    }
}
