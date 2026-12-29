using System;
using System.Collections.Generic;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Owns the authoritative Commander state for every faction and is the only writer of it (D2, D23). The server
/// applies intents and broadcasts a snapshot; a modded client keeps a received copy per faction name and renders
/// it. The role belongs to the faction, not to a player: the wallet and everything else keep running when the
/// claimant leaves, and the role simply becomes claimable again.
/// Every rule that needs a gameplay decision lives in the milestones after this one (M2 onwards); here the state
/// is only claimed, released and (temporarily) credited with debug cash.
/// </summary>
internal static class CommanderStateService
{
    /// <summary>How often the server re-sends a snapshot, so a late joiner or a lost message recovers.</summary>
    private const float HeartbeatSeconds = 10f;

    private const float StatusDurationSeconds = 4f;

    private static readonly Dictionary<FactionHQ, CommanderState> statesByHq = new();
    private static readonly Dictionary<string, CommanderState> receivedByFaction = new(StringComparer.Ordinal);
    private static readonly HashSet<FactionHQ> dirtyHqs = new();
    private static readonly List<FactionHQ> hqScratch = new();

    private static NetworkManagerNuclearOption? manager;
    private static bool wasRunning;
    private static bool loggedRevisionGap;
    private static bool loggedBadState;
    private static float nextHeartbeat;
    private static float statusUntil;
    private static string statusText = string.Empty;

    /// <summary>True while a mission is running, which is the only time Commander state exists.</summary>
    internal static bool Active => MissionManager.IsRunning && MissionManager.CurrentMission != null;

    /// <summary>True when this process is the server (host or dedicated), i.e. when it may write state.</summary>
    internal static bool IsServer
    {
        get
        {
            NetworkManagerNuclearOption? current = ResolveManager();
            return current != null && current.Server != null && current.Server.Active;
        }
    }

    /// <summary>Short status line for the temporary debug overlay; empty when nothing recent happened.</summary>
    internal static string StatusText => Time.unscaledTime <= statusUntil ? statusText : string.Empty;

    /// <summary>
    /// The state the local player looks at: the live state on the server, the received copy on a client. Null
    /// when the local player is a spectator or has not joined a faction yet.
    /// </summary>
    internal static CommanderState? LocalState
    {
        get
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            if (hq == null)
            {
                return null;
            }

            if (IsServer)
            {
                return StateFor(hq);
            }

            return receivedByFaction.TryGetValue(FactionName(hq), out CommanderState state) ? state : null;
        }
    }

    /// <summary>
    /// True when another player holds this faction's Commander seat (U11). The CMD button greys out then: the seat is
    /// one per faction (D3) and claiming it would only fail.
    /// </summary>
    internal static bool IsSeatHeldByOther
    {
        get
        {
            CommanderState? state = LocalState;
            return state != null && state.HasOwner && !IsLocalOwner;
        }
    }

    /// <summary>True when the local player is the claimant of its faction's Commander role.</summary>
    internal static bool IsLocalOwner
    {
        get
        {
            Player? player = LocalPlayer();
            CommanderState? state = LocalState;
            return player != null && state != null && state.IsOwner((uint)player.PlayerIndex);
        }
    }

    /// <summary>The faction's state on the server, created empty on first use. Only valid on the server.</summary>
    internal static CommanderState StateFor(FactionHQ hq)
    {
        if (!statesByHq.TryGetValue(hq, out CommanderState state))
        {
            state = new CommanderState();
            statesByHq[hq] = state;
        }

        return state;
    }

    /// <summary>The faction's state if it already exists, without creating one. Only valid on the server.</summary>
    internal static bool TryGetState(FactionHQ hq, out CommanderState state)
    {
        if (hq != null && statesByHq.TryGetValue(hq, out CommanderState existing))
        {
            state = existing;
            return true;
        }

        state = null!;
        return false;
    }

    /// <summary>Marks a faction's state as changed so its snapshot goes out on this frame's flush.</summary>
    internal static void NotifyChanged(FactionHQ hq)
    {
        if (hq != null)
        {
            dirtyHqs.Add(hq);
        }
    }

    /// <summary>Per-frame driver: reads snapshots on a client, verifies the claimant and heartbeats on the server.</summary>
    internal static void Tick()
    {
        if (!Active)
        {
            if (wasRunning)
            {
                ResetSession();
            }

            return;
        }

        wasRunning = true;

        if (IsServer)
        {
            CommanderEconomyService.Tick();
            CommanderStartingForceService.Tick();
            CommanderOwnershipService.Tick();
            CommanderDepotService.Tick();
            CommanderDisbandService.Tick();
            CommanderProductionService.Tick();
            CommanderBuildOrderService.Tick();
            CommanderNavalService.Tick();
            CommanderOrderQueueService.Tick();
            CommanderArtilleryService.Tick();
            CommanderRepairOrderService.Tick();
            CommanderReverseService.Tick();
            CommanderFacingService.Tick();
            ServerTick();
        }

        CommanderAlertService.Tick();
        CommanderRuinService.Tick();
        CommanderWreckService.Tick();
        CommanderUnitClassCatalog.TickUnmatchedEntries();
        CommanderFlareService.Tick(SceneSingleton<DynamicMap>.i, CommanderTacticalMapService.Instance);
        CommanderOrderMarkerService.Tick();

        // Register the client receive handler before the handshake can ask for the first snapshot, otherwise a
        // snapshot could arrive for a message id this peer has no handler for yet.
        CommanderNet.Tick();
        CommanderHandshake.Tick();
    }

    // ---------------------------------------------------------------- server

    /// <summary>
    /// Sends every faction whose state changed since the last frame, plus a full heartbeat every
    /// <see cref="HeartbeatSeconds"/> so a late joiner or a lost message recovers.
    /// </summary>
    private static void ServerTick()
    {
        bool heartbeat = Time.unscaledTime >= nextHeartbeat;
        if (!heartbeat && dirtyHqs.Count == 0)
        {
            return;
        }

        if (heartbeat)
        {
            nextHeartbeat = Time.unscaledTime + HeartbeatSeconds;
        }

        hqScratch.Clear();
        hqScratch.AddRange(statesByHq.Keys);
        for (int i = 0; i < hqScratch.Count; i++)
        {
            FactionHQ hq = hqScratch[i];
            if (hq == null || hq.faction == null)
            {
                statesByHq.Remove(hq!);
                continue;
            }

            if (!statesByHq.TryGetValue(hq, out CommanderState state))
            {
                continue;
            }

            VerifyOwner(hq, state);
            if (heartbeat || dirtyHqs.Contains(hq))
            {
                CommanderNet.SendSnapshotToHq(hq, state);
            }
        }

        dirtyHqs.Clear();
    }

    /// <summary>The role is the faction's, so a claimant who left simply frees it (D23); nothing else is reset.</summary>
    private static void VerifyOwner(FactionHQ hq, CommanderState state)
    {
        if (!state.HasOwner || OwnerPresent(hq, state.OwnerPlayerId))
        {
            return;
        }

        state.OwnerPlayerId = 0;
        state.OwnerName = string.Empty;
        state.Revision++;
        dirtyHqs.Add(hq);
        CommanderPlugin.Log.LogInfo($"Commander role in {FactionName(hq)} is free again: the claimant left the faction.");
    }

    private static bool OwnerPresent(FactionHQ hq, uint ownerPlayerId)
    {
        List<Player> players = hq.GetPlayers(false);
        for (int i = 0; i < players.Count; i++)
        {
            Player player = players[i];
            if (player != null && player.PlayerIndex == (int)ownerPlayerId)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Server: give the role to a player unless somebody else already holds it.</summary>
    internal static bool TryClaim(FactionHQ hq, Player player, out string error)
    {
        CommanderState state = StateFor(hq);

        // Player indices start at 1 (0 means "unassigned" in the game's own save data), so an unassigned player
        // cannot be identified as the claimant and must not be recorded as owner 0 = unclaimed.
        if (player.PlayerIndex <= 0)
        {
            error = "Your player index is not assigned yet. Try again in a moment.";
            return false;
        }

        uint index = (uint)player.PlayerIndex;

        if (state.OwnerPlayerId == index)
        {
            error = string.Empty;
            return true;
        }

        if (state.OwnerPlayerId != 0u)
        {
            error = $"{OwnerLabel(state)} already commands this faction.";
            return false;
        }

        state.OwnerPlayerId = index;
        state.OwnerName = PlayerName(player);
        state.Revision++;

        // The economy (grant, payouts) and the starting force belong to the faction and start once, on the
        // first claim; they keep running after a release because the wallet and the units are the faction's (D23).
        CommanderEconomyService.EnsureStarted(hq, state);
        CommanderStartingForceService.Queue(hq);

        dirtyHqs.Add(hq);
        error = string.Empty;
        return true;
    }

    /// <summary>Server: only the claimant can give the role up.</summary>
    internal static bool TryRelease(FactionHQ hq, Player player, out string error)
    {
        CommanderState state = StateFor(hq);
        if (!state.IsOwner((uint)player.PlayerIndex))
        {
            error = "You do not command this faction.";
            return false;
        }

        state.OwnerPlayerId = 0;
        state.OwnerName = string.Empty;
        state.Revision++;
        Broadcast(hq);
        error = string.Empty;
        return true;
    }

    /// <summary>Temporary M1 debug credit; the same ownership check a real purchase will have.</summary>
    internal static bool TryDebugAddCash(FactionHQ hq, Player player, float amount, out string error)
    {
        CommanderState state = StateFor(hq);
        if (!state.IsOwner((uint)player.PlayerIndex))
        {
            error = "Claim the Commander role first.";
            return false;
        }

        if (float.IsNaN(amount) || float.IsInfinity(amount))
        {
            error = "Invalid amount.";
            return false;
        }

        CommanderEconomyService.Credit(hq, state, amount, "debug");
        error = string.Empty;
        return true;
    }

    /// <summary>Temporary M3 debug: put one of a chosen definition into the reserve, going through the same cap check.</summary>
    internal static bool TryDebugAddReserve(FactionHQ hq, Player player, out string error)
    {
        CommanderState state = StateFor(hq);
        if (!state.IsOwner((uint)player.PlayerIndex))
        {
            error = "Claim the Commander role first.";
            return false;
        }

        string key = CommanderSettings.DebugReserveUnit;
        return CommanderReserveService.TryAdd(hq, state, key, 1, out error);
    }

    /// <summary>Temporary M3 debug: take one unit back out of the reserve.</summary>
    internal static bool TryDebugTakeReserve(FactionHQ hq, Player player, out string error)
    {
        CommanderState state = StateFor(hq);
        if (!state.IsOwner((uint)player.PlayerIndex))
        {
            error = "Claim the Commander role first.";
            return false;
        }

        string? key = CommanderReserveService.FirstKey(state);
        if (key == null)
        {
            error = "Reserve is empty.";
            return false;
        }

        return CommanderReserveService.TryTake(hq, state, key, 1, out error);
    }

    /// <summary>Server: an intent arrived from a client. The faction is taken from the sender, never from the wire.</summary>
    internal static void HandleIntent(INetworkPlayer? sender, CommanderIntentMessage intent)
    {
        CommanderIntentKind kind = (CommanderIntentKind)intent.Kind;
        float amount = intent.Amount;
        string text = intent.Text ?? string.Empty;
        uint unitId = intent.UnitId;

        if (!IsServer || sender == null)
        {
            return;
        }

        if (!sender!.TryGetPlayer<Player>(out Player player) || player == null)
        {
            return;
        }

        FactionHQ? hq = player.HQ;
        if (hq == null || hq.faction == null)
        {
            return;
        }

        switch (kind)
        {
            case CommanderIntentKind.Claim:
            {
                if (!TryClaim(hq, player, out string error))
                {
                    CommanderPlugin.Log.LogInfo($"Commander claim refused: {error}");

                    // Answer a refused claim too, so the client sees who holds the role instead of a stale picture.
                    Broadcast(hq);
                }

                break;
            }

            case CommanderIntentKind.Release:
                TryRelease(hq, player, out _);
                break;

            case CommanderIntentKind.DebugAddCash:
                if (!TryDebugAddCash(hq, player, amount, out _))
                {
                    Broadcast(hq);
                }

                break;

            case CommanderIntentKind.DebugAddReserve:
                if (!TryDebugAddReserve(hq, player, out string reserveError))
                {
                    CommanderPlugin.Log.LogInfo($"Commander debug reserve refused: {reserveError}");
                    Broadcast(hq);
                }

                break;

            case CommanderIntentKind.DebugTakeReserve:
                if (!TryDebugTakeReserve(hq, player, out string takeError))
                {
                    CommanderPlugin.Log.LogInfo($"Commander debug reserve take refused: {takeError}");
                    Broadcast(hq);
                }

                break;

            case CommanderIntentKind.Dispense:
                if (!TryDispense(hq, player, text, unitId, out string dispenseError))
                {
                    CommanderDepotService.SetStatus(dispenseError);
                    Broadcast(hq);
                }

                break;

            case CommanderIntentKind.Disband:
                if (!TryDisband(hq, player, unitId, out string disbandError))
                {
                    CommanderDepotService.SetStatus(disbandError);
                }

                break;

            case CommanderIntentKind.DestroyUnit:
                if (!TryDestroy(hq, player, unitId, out string destroyError))
                {
                    CommanderDepotService.SetStatus(destroyError);
                }

                break;

            case CommanderIntentKind.CancelDestroy:
                if (!TryCancelDestroy(hq, player, unitId, out string cancelDestroyError))
                {
                    CommanderDepotService.SetStatus(cancelDestroyError);
                }

                break;

            case CommanderIntentKind.CancelDisband:
                if (!TryCancelDisband(hq, player, unitId, out string cancelDisbandError))
                {
                    CommanderDepotService.SetStatus(cancelDisbandError);
                }

                break;

            case CommanderIntentKind.BuildFactory:
                if (!TryBuildFactory(hq, player, text, intent.Text2 ?? string.Empty, intent.X, intent.Y, intent.Z, intent.Yaw, out string buildError))
                {
                    CommanderProductionService.SetStatus(buildError);
                }

                break;

            case CommanderIntentKind.TaskFactory:
                if (!TryTaskFactory(hq, player, unitId, out string taskError))
                {
                    CommanderProductionService.SetStatus(taskError);
                }

                break;

            case CommanderIntentKind.ReleaseFactory:
                if (!TryReleaseFactory(hq, player, unitId, out string releaseError))
                {
                    CommanderProductionService.SetStatus(releaseError);
                }

                break;

            case CommanderIntentKind.PauseFactory:
                if (!TryPauseFactory(hq, player, unitId, amount >= 0.5f, out string pauseError))
                {
                    CommanderProductionService.SetStatus(pauseError);
                }

                break;

            case CommanderIntentKind.CancelBuildOrder:
                if (!TryCancelBuildOrder(hq, player, unitId, out string cancelError))
                {
                    CommanderBuildOrderService.SetStatus(cancelError);
                }

                break;

            case CommanderIntentKind.AssignBuilderToOrder:
                if (!TryAssignBuilderToOrder(hq, player, unitId, intent.TargetId, out string assignError))
                {
                    CommanderBuildOrderService.SetStatus(assignError);
                }

                break;

            case CommanderIntentKind.QuickReinforce:
                if (!TryQuickReinforce(hq, player, text, intent.X, intent.Y, intent.Z, out string reinforceError))
                {
                    CommanderDepotService.SetStatus(reinforceError);
                }

                break;

            case CommanderIntentKind.ClearDispenseQueue:
                if (!TryClearDispenseQueue(hq, player, text, intent.UnitId, out string clearQueueError))
                {
                    CommanderDepotService.SetStatus(clearQueueError);
                }

                break;

            case CommanderIntentKind.LaunchShip:
                if (!TryLaunchShip(hq, player, text, intent.X, intent.Y, intent.Z, out string launchError))
                {
                    CommanderNavalService.SetStatus(launchError);
                }

                break;

            case CommanderIntentKind.QueueOrder:
                if (!TryQueueOrder(
                        hq,
                        player,
                        intent.UnitIds,
                        intent.OrderKind,
                        intent.Amount,
                        intent.X,
                        intent.Y,
                        intent.Z,
                        intent.X2,
                        intent.Y2,
                        intent.Z2,
                        intent.Flags,
                        intent.TargetId,
                        out string queueError))
                {
                    CommanderPlugin.Log.LogInfo($"Commander order refused: {queueError}");
                }

                break;

            case CommanderIntentKind.ClearOrders:
                TryClearOrders(hq, player, intent.UnitIds, out _);
                break;

            case CommanderIntentKind.FaceUnits:
                TryFaceUnits(hq, player, intent.UnitIds, intent.Amount, out _);
                break;

            case CommanderIntentKind.Flare:
                if (!CommanderFlareService.TryEmit(hq, intent.OrderKind, intent.X, intent.Y, intent.Z, intent.Text, out string flareError))
                {
                    CommanderPlugin.Log.LogInfo($"Commander flare refused: {flareError}");
                }

                break;

            case CommanderIntentKind.RebuildStructure:
                if (!TryRebuildStructure(
                        hq,
                        player,
                        intent.Text ?? string.Empty,
                        intent.Text2 ?? string.Empty,
                        intent.X,
                        intent.Y,
                        intent.Z,
                        intent.Yaw,
                        intent.TargetId,
                        out string rebuildError))
                {
                    CommanderPlugin.Log.LogInfo($"Commander rebuild refused: {rebuildError}");
                }

                break;

            case CommanderIntentKind.RepairUnit:
                if (!TryRepairUnit(hq, player, intent.UnitId, intent.TargetId, out string repairError))
                {
                    CommanderPlugin.Log.LogInfo($"Commander repair refused: {repairError}");
                }

                break;

            case CommanderIntentKind.SalvageWreck:
                if (!TrySalvageWreck(hq, player, intent.UnitId, intent.X, intent.Y, intent.Z, out string salvageError))
                {
                    CommanderPlugin.Log.LogInfo($"Commander salvage refused: {salvageError}");
                }

                break;
        }
    }

    /// <summary>Server: order a factory (with one product) or a fortification to be built (D7, D11, D15).</summary>
    internal static bool TryBuildFactory(
        FactionHQ hq,
        Player player,
        string buildingKey,
        string productKey,
        float x,
        float y,
        float z,
        float yaw,
        out string error)
    {
        CommanderState state = StateFor(hq);
        if (!state.IsOwner((uint)player.PlayerIndex))
        {
            error = "Claim the Commander role first.";
            return false;
        }

        var position = new GlobalPosition { x = x, y = y, z = z };
        return CommanderConstructionService.TryOrderBuilding(hq, buildingKey, productKey, position, yaw, out error);
    }

    /// <summary>
    /// Server: rebuild a destroyed Commander building on the spot its ruin sits on (M11-U). It is a normal build
    /// order - the building costs its full price again (D16: destroyed refunds nothing) and a builder raises it
    /// over the usual build time - with the builder that was selected when the ruin was clicked.
    /// </summary>
    internal static bool TryRebuildStructure(
        FactionHQ hq,
        Player player,
        string buildingKey,
        string productKey,
        float x,
        float y,
        float z,
        float yaw,
        uint builderId,
        out string error)
    {
        CommanderState state = StateFor(hq);
        if (!state.IsOwner((uint)player.PlayerIndex))
        {
            error = "Claim the Commander role first.";
            return false;
        }

        var position = new GlobalPosition { x = x, y = y, z = z };
        return CommanderConstructionService.TryOrderBuilding(hq, buildingKey, productKey, position, yaw, out error, builderId);
    }

    /// <summary>Server: order a builder to repair one damaged friendly structure (M11-V).</summary>
    internal static bool TryRepairUnit(FactionHQ hq, Player player, uint builderId, uint targetId, out string error)
    {
        CommanderState state = StateFor(hq);
        if (!state.IsOwner((uint)player.PlayerIndex))
        {
            error = "Claim the Commander role first.";
            return false;
        }

        return CommanderRepairOrderService.TryAssign(hq, builderId, targetId, out error);
    }

    /// <summary>
    /// Server: order a builder to recycle the wreck nearest the clicked point (M13, D51). The wreck itself has no
    /// network id, so the click's world position travels and the server matches its own wreck nearest to it.
    /// </summary>
    internal static bool TrySalvageWreck(
        FactionHQ hq,
        Player player,
        uint builderId,
        float x,
        float y,
        float z,
        out string error)
    {
        CommanderState state = StateFor(hq);
        if (!state.IsOwner((uint)player.PlayerIndex))
        {
            error = "Claim the Commander role first.";
            return false;
        }

        return CommanderWreckService.TryAssign(hq, builderId, x, y, z, out error);
    }

    /// <summary>Server: cancel a pending factory order and refund it in full (UI-3 planned-build card).</summary>
    internal static bool TryCancelBuildOrder(FactionHQ hq, Player player, uint orderId, out string error)
    {
        CommanderState state = StateFor(hq);
        if (!state.IsOwner((uint)player.PlayerIndex))
        {
            error = "Claim the Commander role first.";
            return false;
        }

        return CommanderBuildOrderService.TryCancel(hq, orderId, out error);
    }

    /// <summary>Server: assign a builder (or the closest one when 0) to a pending factory order (UI-3).</summary>
    internal static bool TryAssignBuilderToOrder(FactionHQ hq, Player player, uint orderId, uint builderId, out string error)
    {
        CommanderState state = StateFor(hq);
        if (!state.IsOwner((uint)player.PlayerIndex))
        {
            error = "Claim the Commander role first.";
            return false;
        }

        return CommanderBuildOrderService.TryAssignBuilder(hq, orderId, builderId, out error);
    }

    /// <summary>Server: dispense a reserve unit at the nearest depot and send it to the clicked point (UI-3).</summary>
    internal static bool TryQuickReinforce(FactionHQ hq, Player player, string key, float x, float y, float z, out string error)
    {
        CommanderState state = StateFor(hq);
        if (!state.IsOwner((uint)player.PlayerIndex))
        {
            error = "Claim the Commander role first.";
            return false;
        }

        var destination = new GlobalPosition { x = x, y = y, z = z };
        return CommanderDepotService.TryQuickReinforce(hq, key, destination, out error);
    }

    /// <summary>Server: take over a mission factory so its output feeds the Commander reserve (D10, D27).</summary>
    internal static bool TryTaskFactory(FactionHQ hq, Player player, uint factoryUnitId, out string error)
    {
        CommanderState state = StateFor(hq);
        if (!state.IsOwner((uint)player.PlayerIndex))
        {
            error = "Claim the Commander role first.";
            return false;
        }

        if (!new PersistentID { Id = factoryUnitId }.TryGetUnit(out Unit unit) || unit == null)
        {
            error = "No factory there.";
            return false;
        }

        Factory? factory = unit.GetComponent<Factory>();
        if (factory == null)
        {
            error = "That building is not a factory.";
            return false;
        }

        return CommanderProductionService.TryTask(hq, factory, out error);
    }

    /// <summary>Server: hold or release a Commander factory by hand (command card, U2).</summary>
    internal static bool TryPauseFactory(FactionHQ hq, Player player, uint factoryUnitId, bool paused, out string error)
    {
        CommanderState state = StateFor(hq);
        if (!state.IsOwner((uint)player.PlayerIndex))
        {
            error = "Claim the Commander role first.";
            return false;
        }

        return CommanderProductionService.SetPaused(hq, factoryUnitId, paused, out error);
    }

    /// <summary>Server: hand a tasked mission factory back to the base game's faction supply (D27).</summary>
    internal static bool TryReleaseFactory(FactionHQ hq, Player player, uint factoryUnitId, out string error)
    {
        CommanderState state = StateFor(hq);
        if (!state.IsOwner((uint)player.PlayerIndex))
        {
            error = "Claim the Commander role first.";
            return false;
        }

        return CommanderProductionService.TryRelease(hq, factoryUnitId, out error);
    }

    /// <summary>
    /// Server: dispense one reserve unit at a friendly depot (D25: a depot only takes from the reserve).
    /// <paramref name="depotOwnerUnitId"/> names the depot by its owner unit; 0 falls back to the first friendly one.
    /// </summary>
    internal static bool TryDispense(FactionHQ hq, Player player, string? key, uint depotOwnerUnitId, out string error)
    {
        CommanderState state = StateFor(hq);
        if (!state.IsOwner((uint)player.PlayerIndex))
        {
            error = "Claim the Commander role first.";
            return false;
        }

        VehicleDepot? depot = depotOwnerUnitId != 0u
            ? CommanderDepotService.FindFriendlyDepotByOwnerId(hq, depotOwnerUnitId)
            : CommanderDepotService.FindAnyFriendlyDepot(hq);
        if (depot == null)
        {
            error = "No friendly depot to dispense at.";
            return false;
        }

        return CommanderDepotService.TryDispense(hq, depot, key ?? string.Empty, out error);
    }

    /// <summary>Server: launch a reserve ship at a water rally point (M7, D9).</summary>
    /// <summary>
    /// Server: give a selection one move order (M11-A). No Commander claim is required - these are unit orders on
    /// friendly units, the same as the base game's own destination command; the unit list is filtered to the
    /// sender's faction so a client cannot order another faction's units.
    /// </summary>
    internal static bool TryQueueOrder(
        FactionHQ hq,
        Player player,
        uint[]? unitIds,
        byte orderKind,
        float areaRadius,
        float groundX,
        float groundY,
        float groundZ,
        float waterX,
        float waterY,
        float waterZ,
        byte flags,
        uint targetUnitId,
        out string error)
    {
        if (unitIds == null || unitIds.Length == 0)
        {
            error = "No units were named.";
            return false;
        }

        if (unitIds.Length > CommanderState.MaxSelectionIds)
        {
            error = "Too many units in one order.";
            return false;
        }

        bool append = (flags & CommanderIntentFlags.Append) != 0;
        bool hasGround = (flags & CommanderIntentFlags.Ground) != 0;
        bool hasWater = (flags & CommanderIntentFlags.Water) != 0;
        if (!hasGround && !hasWater)
        {
            error = "The order had no target point.";
            return false;
        }

        var ground = new GlobalPosition { x = groundX, y = groundY, z = groundZ };
        var water = new GlobalPosition { x = waterX, y = waterY, z = waterZ };
        return CommanderOrderQueueService.TryQueueOrders(
            hq,
            unitIds,
            orderKind == 0 ? CommanderOrderKind.Move : (CommanderOrderKind)orderKind,
            ground,
            hasGround,
            water,
            hasWater,
            areaRadius,
            append,
            targetUnitId,
            out error);
    }

    /// <summary>
    /// Server: pivot the listed units to a compass heading (M11-C, right-drag facing). No Commander claim is needed:
    /// these are unit orders on friendly units, and the list is filtered to the sender's faction.
    /// </summary>
    internal static bool TryFaceUnits(FactionHQ hq, Player player, uint[]? unitIds, float headingDegrees, out string error)
    {
        error = "No units were named.";
        if (hq == null || unitIds == null || unitIds.Length == 0 || unitIds.Length > CommanderState.MaxSelectionIds)
        {
            return false;
        }

        int turned = 0;
        for (int i = 0; i < unitIds.Length; i++)
        {
            uint unitId = unitIds[i];
            if (unitId == 0u
                || !new PersistentID { Id = unitId }.TryGetUnit(out Unit unit)
                || unit == null
                || unit.disabled
                || !CommanderGameAccess.IsFriendlyUnit(unit, hq)
                || unit is not GroundVehicle)
            {
                continue;
            }

            CommanderFacingService.Begin(unit, headingDegrees);
            turned++;
        }

        error = turned > 0 ? string.Empty : "No ground unit in the selection can be turned.";
        return turned > 0;
    }

    /// <summary>Pivot the selection to a compass heading (M11-C, right-drag facing). Server shortcut or intent.</summary>
    internal static void RequestFaceUnits(IReadOnlyList<uint> unitIds, float headingDegrees)
    {
        if (unitIds == null || unitIds.Count == 0)
        {
            return;
        }

        uint[] ids = ToArray(unitIds);
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            TryFaceUnits(hq, player, ids, headingDegrees, out _);
            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.FaceUnits, headingDegrees, null, 0u, null, default, 0f, 0u, ids);
    }

    /// <summary>Server: STOP - cancel the current and queued orders of the listed units (M11-A).</summary>
    internal static bool TryClearOrders(FactionHQ hq, Player player, uint[]? unitIds, out string error)
    {
        if (unitIds == null || unitIds.Length == 0)
        {
            error = "No units were named.";
            return false;
        }

        return CommanderOrderQueueService.TryClearOrders(hq, unitIds, out error);
    }

    internal static bool TryLaunchShip(FactionHQ hq, Player player, string? key, float x, float y, float z, out string error)
    {
        CommanderState state = StateFor(hq);
        if (!state.IsOwner((uint)player.PlayerIndex))
        {
            error = "Claim the Commander role first.";
            return false;
        }

        var rally = new GlobalPosition { x = x, y = y, z = z };
        return CommanderNavalService.TryLaunch(hq, key ?? string.Empty, rally, out error);
    }

    /// <summary>Server: clear the queued dispenses of one unit at a depot (right-click on the depot card).</summary>
    internal static bool TryClearDispenseQueue(FactionHQ hq, Player player, string? key, uint depotOwnerUnitId, out string error)
    {
        CommanderState state = StateFor(hq);
        if (!state.IsOwner((uint)player.PlayerIndex))
        {
            error = "Claim the Commander role first.";
            return false;
        }

        return CommanderDepotService.TryClearQueue(hq, key ?? string.Empty, depotOwnerUnitId, out error);
    }

    /// <summary>Server: send one Commander-owned unit back to a depot to be recycled (D16, D36).</summary>
    internal static bool TryDisband(FactionHQ hq, Player player, uint unitId, out string error)
    {
        CommanderState state = StateFor(hq);
        if (!state.IsOwner((uint)player.PlayerIndex))
        {
            error = "Claim the Commander role first.";
            return false;
        }

        if (!CommanderDisbandService.TryOrder(hq, unitId, out error))
        {
            return false;
        }

        bool ship = new PersistentID { Id = unitId }.TryGetUnit(out Unit disbandingUnit) && disbandingUnit is Ship;
        CommanderDepotService.SetStatus(ship
            ? "Ship is sailing back to the sea spawn point to be recycled."
            : "Unit is heading back to the depot to be recycled.");
        return true;
    }

    /// <summary>Server: destroy one Commander-owned unit outright after the grace period (M11-G, D41), no refund.</summary>
    internal static bool TryDestroy(FactionHQ hq, Player player, uint unitId, out string error)
    {
        CommanderState state = StateFor(hq);
        if (!state.IsOwner((uint)player.PlayerIndex))
        {
            error = "Claim the Commander role first.";
            return false;
        }

        return CommanderDisbandService.TryMarkForDestroy(hq, unitId, out error);
    }

    /// <summary>Server: cancel a pending destruction of one unit (M11-G, D41).</summary>
    internal static bool TryCancelDestroy(FactionHQ hq, Player player, uint unitId, out string error)
    {
        CommanderState state = StateFor(hq);
        if (!state.IsOwner((uint)player.PlayerIndex))
        {
            error = "Claim the Commander role first.";
            return false;
        }

        return CommanderDisbandService.TryCancelDestroy(hq, unitId, out error);
    }

    /// <summary>Server: pull a unit back out of its disband drive (M11-G, D41).</summary>
    internal static bool TryCancelDisband(FactionHQ hq, Player player, uint unitId, out string error)
    {
        CommanderState state = StateFor(hq);
        if (!state.IsOwner((uint)player.PlayerIndex))
        {
            error = "Claim the Commander role first.";
            return false;
        }

        return CommanderDisbandService.TryCancelDisband(hq, unitId, out error);
    }

    /// <summary>Server: send a newly announced peer the state of its own faction.</summary>
    internal static void SendCurrentTo(INetworkPlayer player)
    {
        FactionHQ? hq = CommanderNet.PeerHq(player);
        if (hq == null || hq.faction == null)
        {
            return;
        }

        CommanderNet.SendSnapshotToHq(hq, StateFor(hq));
    }

    /// <summary>Queues a snapshot for this faction; the frame's flush sends it.</summary>
    private static void Broadcast(FactionHQ hq)
    {
        if (hq != null && statesByHq.ContainsKey(hq))
        {
            dirtyHqs.Add(hq);
        }
    }

    // ---------------------------------------------------------------- client

    /// <summary>Client: store the server's snapshot for a faction, ignoring anything older than what we have.</summary>
    internal static void ApplyReceived(string? faction, CommanderState? state)
    {
        if (state == null)
        {
            return;
        }

        string name = CommanderState.Clamp(faction, CommanderState.MaxFactionName);
        if (name.Length == 0)
        {
            return;
        }

        if (!state.IsSane(out string reason))
        {
            if (!loggedBadState)
            {
                loggedBadState = true;
                CommanderPlugin.Log.LogWarning($"Dropped an invalid Commander state for {name} ({reason}).");
            }

            return;
        }

        if (receivedByFaction.TryGetValue(name, out CommanderState existing) && existing.Revision > state.Revision)
        {
            if (!loggedRevisionGap)
            {
                loggedRevisionGap = true;
                CommanderPlugin.Log.LogWarning($"Ignored an out-of-order Commander state for {name}.");
            }

            return;
        }

        receivedByFaction[name] = state;
    }

    // ---------------------------------------------------------------- requests

    /// <summary>Local player: claim the role, or release it when already held. Applied locally on the server.</summary>
    internal static void RequestClaimOrRelease()
    {
        if (IsLocalOwner)
        {
            RequestRelease();
        }
        else
        {
            RequestClaim();
        }
    }

    /// <summary>Local player: ask for the Commander role in its faction.</summary>
    internal static void RequestClaim()
    {
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                SetStatus("Join a faction first.");
                return;
            }

            if (!TryClaim(hq, player, out string error))
            {
                SetStatus(error);
                return;
            }

            SetStatus("You command this faction.");
            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.Claim, 0f);
    }

    /// <summary>Local player: give the Commander role up. The faction keeps its wallet and reserve (D23).</summary>
    internal static void RequestRelease()
    {
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TryRelease(hq, player, out string error))
            {
                SetStatus(error);
                return;
            }

            SetStatus("Commander role released.");
            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.Release, 0f);
    }

    /// <summary>Temporary M1 debug: credit the wallet through the same intent path a real purchase will use.</summary>
    internal static void RequestDebugAddCash(float amount)
    {
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TryDebugAddCash(hq, player, amount, out string error))
            {
                SetStatus(error);
                return;
            }

            SetStatus($"Cash {amount:+0;-0}.");
            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.DebugAddCash, amount);
    }

    /// <summary>Temporary M3 debug: add one unit to the reserve through the intent path.</summary>
    internal static void RequestDebugAddReserve()
    {
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TryDebugAddReserve(hq, player, out string error))
            {
                SetStatus(error);
                return;
            }

            SetStatus($"Reserve: {CommanderReserveService.CountOf(StateFor(hq), CommanderSettings.DebugReserveUnit)} of {CommanderSettings.DebugReserveUnit}.");
            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.DebugAddReserve, 0f);
    }

    /// <summary>Temporary M3 debug: take one unit out of the reserve through the intent path.</summary>
    internal static void RequestDebugTakeReserve()
    {
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TryDebugTakeReserve(hq, player, out string error))
            {
                SetStatus(error);
                return;
            }

            SetStatus($"Reserve total {StateFor(hq).ReserveTotal}.");
            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.DebugTakeReserve, 0f);
    }

    /// <summary>Dispense one reserve unit at a friendly depot, as a server call or an intent from a client.</summary>
    internal static void RequestDispense(string key, uint depotOwnerUnitId)
    {
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TryDispense(hq, player, key, depotOwnerUnitId, out string error))
            {
                CommanderDepotService.SetStatus(error);
            }

            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.Dispense, 0f, key, depotOwnerUnitId);
    }

    /// <summary>Launch a reserve ship at a water rally point (M7, D9), server call or client intent.</summary>
    internal static void RequestLaunchShip(string key, GlobalPosition destination)
    {
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TryLaunchShip(hq, player, key, destination.x, destination.y, destination.z, out string error))
            {
                CommanderNavalService.SetStatus(error);
            }

            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.LaunchShip, 0f, key, 0u, null, destination, 0f);
    }

    /// <summary>Clear the queued dispenses of one unit at a depot (right-click on the depot card).</summary>
    internal static void RequestClearDispenseQueue(string key, uint depotOwnerUnitId)
    {
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TryClearDispenseQueue(hq, player, key, depotOwnerUnitId, out string error))
            {
                CommanderDepotService.SetStatus(error);
            }

            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.ClearDispenseQueue, 0f, key, depotOwnerUnitId);
    }

    /// <summary>Order a Commander-owned unit back to a depot to be recycled (D16).</summary>
    internal static void RequestDisband(uint unitId)
    {
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TryDisband(hq, player, unitId, out string error))
            {
                CommanderDepotService.SetStatus(error);
            }
            else
            {
                AddRecycleMarker(hq, unitId);
            }

            return;
        }

        FactionHQ? localHq = CommanderGameAccess.GetLocalHq();
        AddRecycleMarker(localHq, unitId);
        CommanderNet.SendIntent(CommanderIntentKind.Disband, 0f, null, unitId);
    }

    /// <summary>Destroy one Commander-owned unit outright after the grace period (M11-G, D41 - the DEL half of the cell).</summary>
    internal static void RequestDestroy(uint unitId)
    {
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TryDestroy(hq, player, unitId, out string error))
            {
                CommanderDepotService.SetStatus(error);
            }

            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.DestroyUnit, 0f, null, unitId);
    }

    /// <summary>Cancel a pending destruction (M11-G, D41): clicking the cell again while the grace runs.</summary>
    internal static void RequestCancelDestroy(uint unitId)
    {
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TryCancelDestroy(hq, player, unitId, out string error))
            {
                CommanderDepotService.SetStatus(error);
            }

            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.CancelDestroy, 0f, null, unitId);
    }

    /// <summary>Pull a unit back out of its disband drive (M11-G, D41 - the card's CANCEL while it is disbanding).</summary>
    internal static void RequestCancelDisband(uint unitId)
    {
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TryCancelDisband(hq, player, unitId, out string error))
            {
                CommanderDepotService.SetStatus(error);
            }

            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.CancelDisband, 0f, null, unitId);
    }

    /// <summary>
    /// The synced pending removal of a unit (M11-G, D41): 0 when it is not on its way out, otherwise the
    /// <see cref="CommanderPendingRemovalKind"/>; <paramref name="secondsRemaining"/> is the destroy grace left.
    /// </summary>
    internal static byte PendingRemoval(uint unitId, out float secondsRemaining)
    {
        secondsRemaining = 0f;
        CommanderState? state = LocalState;
        if (state == null)
        {
            return 0;
        }

        for (int i = 0; i < state.PendingRemovals.Count; i++)
        {
            if (state.PendingRemovals[i].UnitId == unitId)
            {
                secondsRemaining = state.PendingRemovals[i].SecondsRemaining;
                return state.PendingRemovals[i].Kind;
            }
        }

        return 0;
    }

    /// <summary>
    /// Local order confirmation marker at the point a disbanding unit is heading to (UI-3): the depot gate for a
    /// ground vehicle, the faction's sea spawn point for a ship (M7 remainder).
    /// </summary>
    private static void AddRecycleMarker(FactionHQ? hq, uint unitId)
    {
        if (hq == null || !new PersistentID { Id = unitId }.TryGetUnit(out Unit unit) || unit == null)
        {
            return;
        }

        if (unit is Ship)
        {
            if (CommanderNavalService.EnsureSeaSpawnPoint(hq, out GlobalPosition spawnPoint))
            {
                CommanderOrderMarkerService.Add("RECYCLE", spawnPoint, new Color(0.95f, 0.75f, 0.25f, 0.95f), 3f, unit);
            }

            return;
        }

        VehicleDepot? depot = CommanderDisbandService.FindNearestFriendlyDepot(hq, unit.transform.position);
        if (depot == null)
        {
            return;
        }

        Vector3 gate = CommanderGameAccess.GetDepotGatePosition(depot, 30f);
        CommanderOrderMarkerService.Add("RECYCLE", gate.ToGlobalPosition(), new Color(0.95f, 0.75f, 0.25f, 0.95f), 3f, unit);
    }

    /// <summary>Construct a factory and start it on one product (D7, D11).</summary>
    internal static void RequestBuildFactory(string buildingKey, string productKey, GlobalPosition position, float yaw)
    {
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TryBuildFactory(hq, player, buildingKey, productKey, position.x, position.y, position.z, yaw, out string error))
            {
                CommanderProductionService.SetStatus(error);
            }

            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.BuildFactory, 0f, buildingKey, 0u, productKey, position, yaw);
    }

    /// <summary>
    /// Rebuild a destroyed Commander building (M11-U, right-click a builder on a ruin). Server: the order is placed
    /// at once; client: the same data goes to the server as an intent.
    /// </summary>
    internal static void RequestRebuildStructure(
        string buildingKey,
        string productKey,
        GlobalPosition position,
        float yaw,
        uint builderId)
    {
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TryRebuildStructure(
                    hq,
                    player,
                    buildingKey,
                    productKey,
                    position.x,
                    position.y,
                    position.z,
                    yaw,
                    builderId,
                    out string error))
            {
                CommanderBuildOrderService.SetStatus(error);
            }

            return;
        }

        CommanderNet.SendIntent(
            CommanderIntentKind.RebuildStructure,
            0f,
            buildingKey,
            0u,
            productKey,
            position,
            yaw,
            builderId);
    }

    /// <summary>Order a builder to repair a damaged friendly structure (M11-V, right-click the structure).</summary>
    internal static void RequestRepairUnit(uint builderId, uint targetId)
    {
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TryRepairUnit(hq, player, builderId, targetId, out string error))
            {
                CommanderRepairOrderService.SetStatus(error);
            }

            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.RepairUnit, 0f, null, builderId, null, default, 0f, targetId);
    }

    /// <summary>
    /// Order a builder to recycle a wreck (M13, right-click a wreck with the builder selected). Server: the order is
    /// taken at once; client: the wreck's world position goes to the server as the `SalvageWreck` intent.
    /// </summary>
    internal static void RequestSalvageWreck(uint builderId, GlobalPosition point)
    {
        CommanderOrderMarkerService.Add("SALVAGE", point, new Color(0.55f, 0.85f, 0.45f, 0.95f), 4f, null);
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TrySalvageWreck(hq, player, builderId, point.x, point.y, point.z, out string error))
            {
                CommanderWreckService.SetStatus(error);
            }

            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.SalvageWreck, 0f, null, builderId, null, point);
    }

    /// <summary>Hold or release a Commander factory by hand (command card).</summary>
    internal static void RequestPauseFactory(uint factoryUnitId, bool paused)
    {
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TryPauseFactory(hq, player, factoryUnitId, paused, out string error))
            {
                CommanderProductionService.SetStatus(error);
            }

            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.PauseFactory, paused ? 1f : 0f, null, factoryUnitId);
    }

    /// <summary>Take over a mission factory (D10, D27).</summary>
    internal static void RequestTaskFactory(uint factoryUnitId)
    {
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TryTaskFactory(hq, player, factoryUnitId, out string error))
            {
                CommanderProductionService.SetStatus(error);
            }

            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.TaskFactory, 0f, null, factoryUnitId);
    }

    /// <summary>Cancel a pending factory order and refund it in full (UI-3 planned-build card).</summary>
    internal static void RequestCancelBuildOrder(uint orderId)
    {
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TryCancelBuildOrder(hq, player, orderId, out string error))
            {
                CommanderBuildOrderService.SetStatus(error);
            }

            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.CancelBuildOrder, 0f, null, orderId);
    }

    /// <summary>Send a builder (or the closest one when 0) to a pending factory order (UI-3).</summary>
    internal static void RequestAssignBuilderToOrder(uint orderId, uint builderId)
    {
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TryAssignBuilderToOrder(hq, player, orderId, builderId, out string error))
            {
                CommanderBuildOrderService.SetStatus(error);
            }

            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.AssignBuilderToOrder, 0f, null, orderId, null, default, 0f, builderId);
    }

    /// <summary>Dispense a reserve unit at the nearest depot and drive it to the clicked point (UI-3).</summary>
    internal static void RequestQuickReinforce(string key, GlobalPosition destination)
    {
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TryQuickReinforce(hq, player, key, destination.x, destination.y, destination.z, out string error))
            {
                CommanderDepotService.SetStatus(error);
                return;
            }

            AddReinforceMarker(key, destination);
            return;
        }

        AddReinforceMarker(key, destination);
        CommanderNet.SendIntent(CommanderIntentKind.QuickReinforce, 0f, key, 0u, null, destination, 0f);
    }

    /// <summary>Local order confirmation marker at the target point of a quick reinforce (UI-3).</summary>
    private static void AddReinforceMarker(string key, GlobalPosition destination)
    {
        string label = CommanderGameAccess.TryResolveVehicleDefinition(key, out VehicleDefinition definition)
            ? CommanderGameAccess.GetVehicleLabel(definition).ToUpperInvariant()
            : "UNIT";
        CommanderOrderMarkerService.Add($"REINFORCE {label}", destination, new Color(0.4f, 0.9f, 0.55f, 0.95f), 3f, null);
    }

    /// <summary>Hand a tasked mission factory back (D27).</summary>
    internal static void RequestReleaseFactory(uint factoryUnitId)
    {
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TryReleaseFactory(hq, player, factoryUnitId, out string error))
            {
                CommanderProductionService.SetStatus(error);
            }

            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.ReleaseFactory, 0f, null, factoryUnitId);
    }

    /// <summary>
    /// Give the selection one move order (M11-A, D40/U15). A plain click replaces the units' orders, Shift+click
    /// appends behind them. Server shortcut on the host, intent on a client - the queue is server-owned either way.
    /// </summary>
    internal static void RequestQueueOrder(
        IReadOnlyList<uint> unitIds,
        CommanderOrderKind kind,
        GlobalPosition groundDestination,
        bool hasGround,
        GlobalPosition waterDestination,
        bool hasWater,
        bool append,
        float areaRadius = 0f,
        uint targetUnitId = 0u)
    {
        if (unitIds == null || unitIds.Count == 0 || (!hasGround && !hasWater))
        {
            return;
        }

        byte flags = 0;
        if (append)
        {
            flags |= CommanderIntentFlags.Append;
        }

        if (hasGround)
        {
            flags |= CommanderIntentFlags.Ground;
        }

        if (hasWater)
        {
            flags |= CommanderIntentFlags.Water;
        }

        uint[] ids = ToArray(unitIds);
        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            if (!TryQueueOrder(
                    hq,
                    player,
                    ids,
                    (byte)kind,
                    areaRadius,
                    groundDestination.x,
                    groundDestination.y,
                    groundDestination.z,
                    waterDestination.x,
                    waterDestination.y,
                    waterDestination.z,
                    flags,
                    targetUnitId,
                    out string error))
            {
                CommanderPlugin.Log.LogInfo($"Commander order refused: {error}");
            }

            return;
        }

        CommanderNet.SendIntent(
            CommanderIntentKind.QueueOrder,
            areaRadius,
            null,
            0u,
            null,
            groundDestination,
            0f,
            targetUnitId,
            ids,
            flags,
            waterDestination,
            (byte)kind);
    }

    /// <summary>STOP: cancel the current and queued orders of the listed units (M11-A). Server shortcut or intent.</summary>
    internal static void RequestClearOrders(IReadOnlyList<uint> unitIds)
    {
        if (unitIds == null || unitIds.Count == 0)
        {
            return;
        }

        if (IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            Player? player = LocalPlayer();
            if (hq == null || player == null)
            {
                return;
            }

            TryClearOrders(hq, player, ToArray(unitIds), out _);
            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.ClearOrders, 0f, null, 0u, null, default, 0f, 0u, ToArray(unitIds));
    }

    private static uint[] ToArray(IReadOnlyList<uint> unitIds)
    {
        int count = Mathf.Min(unitIds.Count, CommanderState.MaxSelectionIds);
        var array = new uint[count];
        for (int i = 0; i < count; i++)
        {
            array[i] = unitIds[i];
        }

        return array;
    }

    // ---------------------------------------------------------------- session

    /// <summary>Forget everything tied to the running mission: the state, the peers and the handler flags.</summary>
    internal static void ResetSession()
    {
        statesByHq.Clear();
        receivedByFaction.Clear();
        dirtyHqs.Clear();
        hqScratch.Clear();
        wasRunning = false;
        nextHeartbeat = 0f;
        statusUntil = 0f;
        statusText = string.Empty;
        loggedRevisionGap = false;
        loggedBadState = false;
        manager = null;
        CommanderEconomyService.ResetSession();
        CommanderStartingForceService.ResetSession();
        CommanderOwnershipService.ResetSession();
        CommanderGameAccess.ResetDefinitionCache();
        CommanderFactoryCatalog.ResetCache();
        CommanderDepotService.ResetSession();
        CommanderDisbandService.ResetSession();
        CommanderProductionService.ResetSession();
        CommanderBuildOrderService.ResetSession();
        CommanderNavalService.ResetSession();
        CommanderOrderQueueService.ResetSession();
        CommanderResupplyService.ResetSession();
        CommanderRepairOrderService.ResetSession();
        CommanderRuinService.ResetSession();
        CommanderWreckService.ResetSession();
        CommanderUnitClassCatalog.ResetCache();
        CommanderPairedSpawnService.ResetCache();
        CommanderArtilleryService.ResetSession();
        CommanderReverseService.ResetSession();
        CommanderFacingService.ResetSession();
        CommanderAlertService.ResetSession();
        CommanderFlareService.ResetSession();
        CommanderOrderMarkerService.ResetSession();
        CommanderNet.ResetSession();
        CommanderHandshake.Reset();
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>The name a faction is keyed by on the wire; empty when the HQ has no faction.</summary>
    internal static string FactionName(FactionHQ? hq)
    {
        if (hq == null || hq.faction == null)
        {
            return string.Empty;
        }

        string name = hq.faction.factionName;
        if (string.IsNullOrEmpty(name))
        {
            name = hq.faction.factionExtendedName;
        }

        return CommanderState.Clamp(name, CommanderState.MaxFactionName);
    }

    /// <summary>How the claimant is shown in the UI and in status lines.</summary>
    internal static string OwnerLabel(CommanderState? state)
    {
        if (state == null || !state.HasOwner)
        {
            return "none";
        }

        return string.IsNullOrEmpty(state.OwnerName) ? $"player {state.OwnerPlayerId}" : state.OwnerName;
    }

    private static string PlayerName(Player player)
    {
        try
        {
            return CommanderState.Clamp(
                player.GetDisplayName(PlayerNameContext.ChatOrLeaderboard),
                CommanderState.MaxOwnerName);
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private static Player? LocalPlayer()
    {
        return GameManager.GetLocalPlayer<Player>(out Player player) && player != null ? player : null;
    }

    private static NetworkManagerNuclearOption? ResolveManager()
    {
        if (manager != null)
        {
            return manager;
        }

        if (!NetworkManagerNuclearOption.IsLoaded)
        {
            return null;
        }

        try
        {
            manager = NetworkManagerNuclearOption.i;
        }
        catch (Exception)
        {
            return null;
        }

        return manager;
    }

    private static void SetStatus(string text)
    {
        statusText = text ?? string.Empty;
        statusUntil = Time.unscaledTime + StatusDurationSeconds;
    }
}
