using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Wreckage recycling (M13, D51, owner request: "builder units can recycle and remove wreckage and return 20% of the
/// unit price to the commander by doing so").
///
/// <para>The base game leaves a <see cref="Wreckage"/> behind every destroyed vehicle (it is spawned locally on every
/// peer and carries no unit id or price), keeps it in <c>MissionManager.listWrecks</c> and blocks the
/// <c>BattlefieldGrid</c> with an <c>Obstacle</c> until <c>Wreckage.Disintegrate()</c> removes both. A builder
/// right-clicked on a wreck drives there; on arrival the server pays <c>WreckSalvageRefundPercent</c> (default 20%) of
/// the wreck's unit price into the Commander wallet through the one credit door, and the wreck is cleared on every
/// peer: the payout adds a synced <see cref="CommanderSalvageEntry"/> at the wreck's position and each peer calls
/// <c>Wreckage.Disintegrate()</c> on its own copy - the base object is not networked, so a server-only call would
/// leave the client's wreck behind.</para>
///
/// <para>The price is remembered, not read from the wreck: a <c>GroundVehicle.SpawnWreckage</c> postfix records the
/// destroyed vehicle's definition, the price paid for it when it was a Commander unit (D35) or its definition value
/// otherwise, and the wreck list sweep matches the record to the wreck the game just created.</para>
///
/// <para>Server (registry, orders, payout) and client (clearing the local wreck copy of a synced payout) both run the
/// same tick; the server-only parts are guarded.</para>
/// </summary>
internal static class CommanderWreckService
{
    private const float TickIntervalSeconds = 0.5f;
    private const float DriveReissueSeconds = 6f;

    /// <summary>How long a recorded spawn waits for its <see cref="Wreckage"/> to appear in the wreck list.</summary>
    private const float PendingSpawnWindowSeconds = 20f;
    private const float PendingSpawnMatchMeters = 30f;

    /// <summary>How far from the clicked point the server looks for the wreck the client clicked on.</summary>
    private const float ClickMatchMeters = 12f;

    /// <summary>How close to the salvaged position a peer clears its local wreck copy (it may have rolled a little).</summary>
    private const float ClearMatchMeters = 10f;

    /// <summary>How long a Commander unit's paid price is remembered after it leaves the owned list, for its wreck.</summary>
    private const float PaidPriceMemorySeconds = 180f;

    private sealed class WreckRecord
    {
        internal Wreckage? Wreck;
        internal string DefinitionKey = string.Empty;
        internal float Price;
        internal GlobalPosition Position;
    }

    private sealed class PendingWreck
    {
        internal string DefinitionKey = string.Empty;
        internal float Price;
        internal Vector3 Position;
        internal float RecordedAt;
    }

    private sealed class PaidPrice
    {
        internal float Paid;
        internal float RecordedAt;
    }

    private sealed class SalvageOrder
    {
        internal uint BuilderId;
        internal Wreckage? Wreck;
        internal string DefinitionKey = string.Empty;
        internal float Price;
        internal Vector3 LastKnownPosition;
        internal float NextDriveAt;
    }

    private static readonly Dictionary<Wreckage, WreckRecord> recordsByWreck = new();
    private static readonly List<PendingWreck> pendingSpawns = new();
    private static readonly Dictionary<uint, PaidPrice> paidByUnitId = new();
    private static readonly Dictionary<uint, SalvageOrder> ordersByBuilder = new();
    private static readonly HashSet<uint> appliedSalvageIds = new();
    private static readonly List<uint> scratch = new();
    private static readonly List<Wreckage> deadWreckScratch = new();
    private static readonly List<Wreckage> deadRecordsScratch = new();
    private static uint nextSalvageId = 1u;
    private static float nextTickAt;
    private static float statusUntil;
    private static string statusText = string.Empty;

    internal static string StatusText => Time.unscaledTime <= statusUntil ? statusText : string.Empty;

    internal static void SetStatus(string? text)
    {
        statusText = text ?? string.Empty;
        statusUntil = Time.unscaledTime + 4f;
    }

    /// <summary>
    /// Called from the <c>GroundVehicle.SpawnWreckage</c> postfix on every peer: remembers which unit the wreck about
    /// to be created belongs to and what it is worth, so the wreck list sweep can price it.
    /// </summary>
    internal static void NoteWreckSpawn(Unit? vehicle)
    {
        if (vehicle == null || vehicle.definition == null)
        {
            return;
        }

        string key = CommanderGameAccess.GetDefinitionKey(vehicle.definition);
        if (key.Length == 0)
        {
            return;
        }

        uint unitId = vehicle.persistentID.Id;
        float price = unitId != 0u && paidByUnitId.TryGetValue(unitId, out PaidPrice? paid)
            ? paid.Paid
            : CommanderProductionRules.GetCost(vehicle.definition);

        pendingSpawns.Add(new PendingWreck
        {
            DefinitionKey = key,
            Price = Mathf.Max(0f, price),
            Position = vehicle.transform.position,
            RecordedAt = Time.unscaledTime,
        });

        while (pendingSpawns.Count > 32)
        {
            pendingSpawns.RemoveAt(0);
        }
    }

    /// <summary>True while the builder holds a hand-issued salvage order (it is busy, not a free builder).</summary>
    internal static bool HasOrder(uint builderId)
    {
        return builderId != 0u && ordersByBuilder.ContainsKey(builderId);
    }

    /// <summary>Drops a builder's salvage order (it was given another order, or the wreck is gone).</summary>
    internal static void Cancel(uint builderId)
    {
        ordersByBuilder.Remove(builderId);
    }

    internal static void ResetSession()
    {
        recordsByWreck.Clear();
        pendingSpawns.Clear();
        paidByUnitId.Clear();
        ordersByBuilder.Clear();
        appliedSalvageIds.Clear();
        scratch.Clear();
        deadWreckScratch.Clear();
        deadRecordsScratch.Clear();
        nextSalvageId = 1u;
        nextTickAt = 0f;
        statusUntil = 0f;
        statusText = string.Empty;
    }

    /// <summary>
    /// Server: order a builder to recycle the wreck nearest the clicked point. Anything the builder was doing is
    /// dropped (a player order wins, M11-L).
    /// </summary>
    internal static bool TryAssign(FactionHQ hq, uint builderId, float x, float y, float z, out string error)
    {
        if (hq == null || hq.faction == null)
        {
            error = "No faction.";
            return false;
        }

        if (builderId == 0u || !new PersistentID { Id = builderId }.TryGetUnit(out Unit builder) || builder == null || builder.disabled)
        {
            error = "No builder selected.";
            return false;
        }

        if (!CommanderGameAccess.IsFriendlyUnit(builder, hq) || !CommanderConstructionService.IsBuilder(builder))
        {
            error = "That unit cannot recycle wreckage.";
            return false;
        }

        var clickPoint = new GlobalPosition { x = x, y = y, z = z };
        WreckRecord? record = FindRecordNear(clickPoint);
        if (record?.Wreck == null)
        {
            error = "No wreckage there to recycle.";
            return false;
        }

        if (CommanderSettings.WreckSalvageRefundPercent <= 0f)
        {
            error = "Wreckage recycling is disabled.";
            return false;
        }

        CommanderOrderQueueService.TryClearOrders(hq, new[] { builderId }, out _);
        CommanderBuildOrderService.ReleaseBuilderForUnit(builderId, holdForPlayer: true);
        CommanderDisbandService.CancelDisband(builderId);
        CommanderDisbandService.CancelDestroy(builderId);

        ordersByBuilder[builderId] = new SalvageOrder
        {
            BuilderId = builderId,
            Wreck = record.Wreck,
            DefinitionKey = record.DefinitionKey,
            Price = record.Price,
            LastKnownPosition = record.Wreck.transform.position,
            NextDriveAt = 0f,
        };

        Drive(builder, record.Wreck.transform.position, 0f);
        CommanderPlugin.Log.LogInfo(
            $"Commander salvage: {CommanderGameAccess.GetUnitLabel(builder)} drives to the wreck of "
            + $"{CommanderGameAccess.GetDefinitionLabel(record.DefinitionKey)}.");
        error = string.Empty;
        return true;
    }

    /// <summary>Server: the payout a wreck is worth under the salvage share (D51).</summary>
    internal static float GetRefund(float price)
    {
        if (price <= 0f || float.IsNaN(price) || float.IsInfinity(price))
        {
            return 0f;
        }

        return Mathf.Max(0f, price) * Mathf.Clamp01(CommanderSettings.WreckSalvageRefundPercent);
    }

    /// <summary>
    /// Server tick part one: refresh the wreck registry from the game's own wreck list and advance every salvage
    /// order. Also runs on clients, where it only applies the synced payouts to clear local wreck copies.
    /// </summary>
    internal static void Tick()
    {
        if (Time.unscaledTime < nextTickAt)
        {
            return;
        }

        nextTickAt = Time.unscaledTime + TickIntervalSeconds;

        ClearSalvagedFromSyncedState();

        if (!CommanderStateService.IsServer)
        {
            return;
        }

        RefreshPaidPrices();
        RefreshRecords();
        AdvanceOrders();
    }

    /// <summary>Server: remembers what each Commander unit was paid for, so its wreck can be priced after death.</summary>
    private static void RefreshPaidPrices()
    {
        CommanderState? state = CommanderStateService.LocalState;
        if (state != null)
        {
            for (int i = 0; i < state.OwnedUnits.Count; i++)
            {
                CommanderOwnedUnitEntry entry = state.OwnedUnits[i];
                if (entry.UnitId == 0u)
                {
                    continue;
                }

                paidByUnitId[entry.UnitId] = new PaidPrice
                {
                    Paid = entry.Paid,
                    RecordedAt = Time.unscaledTime,
                };
            }
        }

        scratch.Clear();
        foreach (KeyValuePair<uint, PaidPrice> pair in paidByUnitId)
        {
            if (Time.unscaledTime - pair.Value.RecordedAt > PaidPriceMemorySeconds)
            {
                scratch.Add(pair.Key);
            }
        }

        for (int i = 0; i < scratch.Count; i++)
        {
            paidByUnitId.Remove(scratch[i]);
        }
    }

    /// <summary>
    /// Server: walks the game's wreck list, registers every wreck not seen yet (matching it to the recorded spawn so
    /// it carries its unit's price) and drops the records of wrecks that have decayed or been removed.
    /// </summary>
    private static void RefreshRecords()
    {
        MissionManager? manager = NetworkSceneSingleton<MissionManager>.i;
        List<Wreckage>? wrecks = manager != null ? manager.listWrecks : null;
        if (wrecks == null)
        {
            return;
        }

        for (int i = 0; i < wrecks.Count; i++)
        {
            Wreckage wreck = wrecks[i];
            if (wreck == null || recordsByWreck.ContainsKey(wreck))
            {
                continue;
            }

            Vector3 position = wreck.transform.position;
            PendingWreck? pending = TakeMatchingSpawn(position);
            recordsByWreck[wreck] = new WreckRecord
            {
                Wreck = wreck,
                DefinitionKey = pending != null ? pending.DefinitionKey : string.Empty,
                Price = pending != null ? pending.Price : 0f,
                Position = wreck.transform.GlobalPosition(),
            };
        }

        deadWreckScratch.Clear();
        foreach (KeyValuePair<Wreckage, WreckRecord> pair in recordsByWreck)
        {
            Wreckage? wreck = pair.Key;
            if (wreck == null || !wrecks.Contains(wreck))
            {
                if (wreck != null)
                {
                    deadWreckScratch.Add(wreck);
                }

                deadRecordsScratch.Add(pair.Key);
                continue;
            }

            pair.Value.Position = wreck.transform.GlobalPosition();
        }

        for (int i = 0; i < deadRecordsScratch.Count; i++)
        {
            recordsByWreck.Remove(deadRecordsScratch[i]);
        }

        for (int i = 0; i < deadWreckScratch.Count; i++)
        {
            CancelOrdersOn(deadWreckScratch[i]);
        }

        // A recorded spawn whose wreck never appeared (the vehicle left none) simply ages out.
        for (int i = pendingSpawns.Count - 1; i >= 0; i--)
        {
            if (Time.unscaledTime - pendingSpawns[i].RecordedAt > PendingSpawnWindowSeconds)
            {
                pendingSpawns.RemoveAt(i);
            }
        }
    }

    private static PendingWreck? TakeMatchingSpawn(Vector3 position)
    {
        int bestIndex = -1;
        float bestDistance = PendingSpawnMatchMeters * PendingSpawnMatchMeters;
        for (int i = pendingSpawns.Count - 1; i >= 0; i--)
        {
            PendingWreck pending = pendingSpawns[i];
            float squareDistance = (pending.Position - position).sqrMagnitude;
            if (squareDistance <= bestDistance)
            {
                bestDistance = squareDistance;
                bestIndex = i;
            }
        }

        if (bestIndex < 0)
        {
            return null;
        }

        PendingWreck matched = pendingSpawns[bestIndex];
        pendingSpawns.RemoveAt(bestIndex);
        return matched;
    }

    /// <summary>Server: drives every builder at its wreck and pays out when it arrives.</summary>
    private static void AdvanceOrders()
    {
        if (ordersByBuilder.Count == 0)
        {
            return;
        }

        scratch.Clear();
        scratch.AddRange(ordersByBuilder.Keys);

        for (int i = 0; i < scratch.Count; i++)
        {
            uint builderId = scratch[i];
            if (!ordersByBuilder.TryGetValue(builderId, out SalvageOrder? order))
            {
                continue;
            }

            if (!new PersistentID { Id = builderId }.TryGetUnit(out Unit builder) || builder == null || builder.disabled)
            {
                ordersByBuilder.Remove(builderId);
                continue;
            }

            Wreckage? wreck = order.Wreck;
            if (wreck == null || !IsWreckAlive(wreck))
            {
                ordersByBuilder.Remove(builderId);
                SetStatus("The wreck is gone; salvage cancelled.");
                continue;
            }

            Vector3 wreckPosition = wreck.transform.position;
            float range = Mathf.Max(10f, CommanderSettings.WreckSalvageRangeMeters);
            if (CommanderGameAccess.HorizontalDistance(builder.transform.position, wreckPosition) <= range)
            {
                CompleteSalvage(builder, order, wreck);
                continue;
            }

            order.LastKnownPosition = wreckPosition;
            Drive(builder, wreckPosition, DriveReissueSeconds);
        }
    }

    private static void CompleteSalvage(Unit builder, SalvageOrder order, Wreckage wreck)
    {
        ordersByBuilder.Remove(order.BuilderId);
        recordsByWreck.Remove(wreck);

        string label = order.DefinitionKey.Length > 0
            ? CommanderGameAccess.GetDefinitionLabel(order.DefinitionKey)
            : "wreck";
        float refund = GetRefund(order.Price);
        FactionHQ? hq = builder.NetworkHQ;

        if (refund > 0f && hq != null && CommanderStateService.TryGetState(hq, out CommanderState state))
        {
            CommanderEconomyService.Credit(hq, state, refund, $"salvage: {label}");
        }

        AddSalvagedEntry(hq, wreck.transform.GlobalPosition());
        CommanderPlugin.Log.LogInfo(
            $"Commander salvage: {CommanderGameAccess.GetUnitLabel(builder)} recycled the wreck of {label} "
            + $"for {refund:0.0} (price {order.Price:0.0}, {CommanderSettings.WreckSalvageRefundPercent:P0}).");
        SetStatus($"{label} wreck recycled for {refund:0}.");
    }

    /// <summary>Server: adds the synced payout entry every peer uses to clear its local wreck copy.</summary>
    private static void AddSalvagedEntry(FactionHQ? hq, GlobalPosition position)
    {
        if (hq == null || !CommanderStateService.TryGetState(hq, out CommanderState state))
        {
            return;
        }

        uint id = nextSalvageId++;
        state.SalvagedWrecks.Insert(0, new CommanderSalvageEntry
        {
            SalvageId = id,
            X = position.x,
            Y = position.y,
            Z = position.z,
        });
        while (state.SalvagedWrecks.Count > CommanderState.MaxSalvagedWrecks)
        {
            state.SalvagedWrecks.RemoveAt(state.SalvagedWrecks.Count - 1);
        }

        state.Revision++;
        CommanderStateService.NotifyChanged(hq);
    }

    /// <summary>
    /// Every peer: for each synced salvage entry not applied yet, clears the local wreck copy near its position with
    /// the base game's own <c>Wreckage.Disintegrate()</c> (colliders, terrain obstacle, wreck list entry and the
    /// debris puff).
    /// </summary>
    private static void ClearSalvagedFromSyncedState()
    {
        CommanderState? state = CommanderStateService.LocalState;
        if (state == null || state.SalvagedWrecks.Count == 0)
        {
            return;
        }

        for (int i = 0; i < state.SalvagedWrecks.Count; i++)
        {
            CommanderSalvageEntry entry = state.SalvagedWrecks[i];
            if (entry.SalvageId == 0u || !appliedSalvageIds.Add(entry.SalvageId))
            {
                continue;
            }

            var position = new GlobalPosition(entry.X, entry.Y, entry.Z);
            Wreckage? wreck = FindLocalWreckNear(position);
            if (wreck != null)
            {
                try
                {
                    wreck.Disintegrate();
                }
                catch (System.Exception exception)
                {
                    CommanderPlugin.Log.LogWarning($"Commander salvage: wreck removal failed: {exception.Message}");
                }
            }
        }
    }

    private static Wreckage? FindLocalWreckNear(GlobalPosition position)
    {
        MissionManager? manager = NetworkSceneSingleton<MissionManager>.i;
        List<Wreckage>? wrecks = manager != null ? manager.listWrecks : null;
        if (wrecks == null)
        {
            return null;
        }

        Vector3 point = position.ToLocalPosition();
        Wreckage? nearest = null;
        float bestDistance = ClearMatchMeters * ClearMatchMeters;
        for (int i = 0; i < wrecks.Count; i++)
        {
            Wreckage wreck = wrecks[i];
            if (wreck == null)
            {
                continue;
            }

            float squareDistance = (wreck.transform.position - point).sqrMagnitude;
            if (squareDistance <= bestDistance)
            {
                bestDistance = squareDistance;
                nearest = wreck;
            }
        }

        return nearest;
    }

    private static bool IsWreckAlive(Wreckage wreck)
    {
        MissionManager? manager = NetworkSceneSingleton<MissionManager>.i;
        return wreck != null && manager != null && manager.listWrecks != null && manager.listWrecks.Contains(wreck);
    }

    private static WreckRecord? FindRecordNear(GlobalPosition position)
    {
        Vector3 point = position.ToLocalPosition();
        WreckRecord? nearest = null;
        float bestDistance = ClickMatchMeters * ClickMatchMeters;
        foreach (KeyValuePair<Wreckage, WreckRecord> pair in recordsByWreck)
        {
            WreckRecord record = pair.Value;
            if (pair.Key == null || record.Wreck == null)
            {
                continue;
            }

            float squareDistance = (record.Wreck.transform.position - point).sqrMagnitude;
            if (squareDistance <= bestDistance)
            {
                bestDistance = squareDistance;
                nearest = record;
            }
        }

        return nearest;
    }

    private static void CancelOrdersOn(Wreckage wreck)
    {
        scratch.Clear();
        foreach (KeyValuePair<uint, SalvageOrder> pair in ordersByBuilder)
        {
            if (ReferenceEquals(pair.Value.Wreck, wreck))
            {
                scratch.Add(pair.Key);
            }
        }

        for (int i = 0; i < scratch.Count; i++)
        {
            ordersByBuilder.Remove(scratch[i]);
        }
    }

    /// <summary>
    /// Sends the builder toward the wreck, re-issued every <paramref name="intervalSeconds"/> while it is out of
    /// range (a rolling wreck may have moved). Arrival uses <see cref="CommanderSettings.WreckSalvageRangeMeters"/>.
    /// </summary>
    private static void Drive(Unit builder, Vector3 targetPosition, float intervalSeconds)
    {
        if (intervalSeconds > 0f && ordersByBuilder.TryGetValue(builder.persistentID.Id, out SalvageOrder? order))
        {
            if (Time.unscaledTime < order.NextDriveAt)
            {
                return;
            }

            order.NextDriveAt = Time.unscaledTime + intervalSeconds;
        }

        Vector3 from = builder.transform.position;
        Vector3 direction = targetPosition - from;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.01f)
        {
            return;
        }

        float range = Mathf.Max(10f, CommanderSettings.WreckSalvageRangeMeters);
        // Aim a little inside the interaction range so the builder does not have to drive right onto the wreck.
        float stopDistance = Mathf.Min(direction.magnitude, range * 0.6f);
        GlobalPosition waypoint = (targetPosition - direction.normalized * stopDistance).ToGlobalPosition();
        CommanderGameAccess.SetUnitHoldPosition(builder, false);
        if (builder is ICommandable commandable)
        {
            commandable.UnitCommand?.SetDestination(waypoint, playerCommand: false);
        }
    }
}
