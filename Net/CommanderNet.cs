using System;
using System.Collections.Generic;
using System.Reflection;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Carries Commander state over the game's own Mirage connection: snapshots from the server to modded peers,
/// intents from a modded client to the server. Every mechanic here is the one the game's own messages use and the
/// one the sibling nocampaign mod proves in this ecosystem (D24): a type-name-hash id from
/// <see cref="MessagePacker"/>, a handler on the <see cref="MessageHandler"/>, writer/reader delegates installed on
/// <c>Writer&lt;T&gt;</c>/<c>Reader&lt;T&gt;</c>. A message is never sent to a peer that has not announced itself:
/// Mirage charges error points for an unknown id and disconnects the player when that bucket runs dry, so
/// unmodified clients must stay invisible to this class.
/// </summary>
internal static class CommanderNet
{
    private static bool serializersReady;
    private static bool failed;
    private static bool serverHandlerRegistered;
    private static bool clientHandlerRegistered;
    private static NetworkManagerNuclearOption? manager;

    /// <summary>Installs message ids, writers and readers once. A collision or API change disables sync, never the game.</summary>
    internal static bool Register()
    {
        if (serializersReady)
        {
            return true;
        }

        if (failed)
        {
            return false;
        }

        try
        {
            SetWriter<CommanderHelloMessage>(delegate(NetworkWriter writer, CommanderHelloMessage message)
            {
                writer.WriteByte(message.Protocol);
            });
            SetReader<CommanderHelloMessage>(delegate(NetworkReader reader)
            {
                return new CommanderHelloMessage { Protocol = reader.ReadByte() };
            });

            SetWriter<CommanderIntentMessage>(WriteIntent);
            SetReader<CommanderIntentMessage>(ReadIntent);
            SetWriter<CommanderSnapshotMessage>(WriteSnapshot);
            SetReader<CommanderSnapshotMessage>(ReadSnapshot);

            MessagePacker.RegisterMessage<CommanderHelloMessage>();
            MessagePacker.RegisterMessage<CommanderIntentMessage>();
            MessagePacker.RegisterMessage<CommanderSnapshotMessage>();
            serializersReady = true;
            return true;
        }
        catch (Exception exception)
        {
            failed = true;
            CommanderPlugin.Log.LogWarning($"Commander state sync unavailable: {exception.Message}");
            return false;
        }
    }

    /// <summary>Installs the receive handlers for the session that is running. Called every frame; cheap.</summary>
    internal static void Tick()
    {
        if (!serializersReady || failed || !ResolveManager())
        {
            return;
        }

        if (manager!.Server != null && manager.Server.Active)
        {
            if (!serverHandlerRegistered)
            {
                serverHandlerRegistered = EnsureServerIntentHandler(manager.Server.MessageHandler);
            }
        }
        else
        {
            serverHandlerRegistered = false;
        }

        if (manager.Client == null || !manager.Client.Active)
        {
            clientHandlerRegistered = false;
            return;
        }

        if (clientHandlerRegistered)
        {
            return;
        }

        MessageHandler? handler = manager.Client.MessageHandler;
        if (handler == null)
        {
            return;
        }

        try
        {
            handler.RegisterHandler<CommanderSnapshotMessage>(OnSnapshot, false);
            clientHandlerRegistered = true;
        }
        catch (Exception exception)
        {
            failed = true;
            CommanderPlugin.Log.LogWarning($"Commander state receive unavailable: {exception.Message}");
        }
    }

    /// <summary>Server side: installs the hello handler while a server session is active.</summary>
    internal static bool EnsureServerHelloHandler(MessageHandler? handler)
    {
        if (!serializersReady || failed || handler == null)
        {
            return false;
        }

        try
        {
            handler.RegisterHandler<CommanderHelloMessage>(CommanderHandshake.OnHello, false);
            return true;
        }
        catch (Exception exception)
        {
            failed = true;
            CommanderPlugin.Log.LogWarning($"Commander handshake receive unavailable: {exception.Message}");
            return false;
        }
    }

    private static bool EnsureServerIntentHandler(MessageHandler? handler)
    {
        if (handler == null)
        {
            return false;
        }

        try
        {
            handler.RegisterHandler<CommanderIntentMessage>(OnIntent, false);
            return true;
        }
        catch (Exception exception)
        {
            failed = true;
            CommanderPlugin.Log.LogWarning($"Commander intent receive unavailable: {exception.Message}");
            return false;
        }
    }

    /// <summary>Sends a faction's state to the modded peers that are in that faction. Spectators get nothing.</summary>
    internal static void SendSnapshotToHq(FactionHQ? hq, CommanderState state)
    {
        if (!serializersReady || failed || hq == null || state == null)
        {
            return;
        }

        IList<CommanderHandshake.Peer> peers = CommanderHandshake.Peers;
        if (peers.Count == 0)
        {
            return;
        }

        string faction = CommanderStateService.FactionName(hq);
        if (faction.Length == 0)
        {
            return;
        }

        var message = new CommanderSnapshotMessage
        {
            Protocol = CommanderState.CurrentProtocol,
            Faction = faction,
            State = state,
        };

        for (int i = peers.Count - 1; i >= 0; i--)
        {
            CommanderHandshake.Peer? peer = peers[i];
            if (peer == null || peer.Player == null || !peer.Player.IsConnected)
            {
                peers.RemoveAt(i);
                continue;
            }

            if (peer.Protocol != CommanderState.CurrentProtocol)
            {
                continue;
            }

            if (!ReferenceEquals(PeerHq(peer.Player), hq))
            {
                continue;
            }

            Send(peer.Player, message);
        }
    }

    /// <summary>Client side: asks the server to act on the local player's behalf. The server answers with a snapshot.</summary>
    internal static void SendIntent(
        CommanderIntentKind kind,
        float amount,
        string? text = null,
        uint unitId = 0u,
        string? text2 = null,
        GlobalPosition position = default,
        float yaw = 0f,
        uint targetId = 0u,
        uint[]? unitIds = null,
        byte flags = 0,
        GlobalPosition secondPoint = default,
        byte orderKind = 0)
    {
        if (!serializersReady || failed || !ResolveManager())
        {
            return;
        }

        if (manager!.Client == null || !manager.Client.Active)
        {
            return;
        }

        try
        {
            var message = new CommanderIntentMessage
            {
                Protocol = CommanderState.CurrentProtocol,
                Kind = (byte)kind,
                Amount = amount,
                Text = text ?? string.Empty,
                Text2 = text2 ?? string.Empty,
                UnitId = unitId,
                TargetId = targetId,
                X = position.x,
                Y = position.y,
                Z = position.z,
                Yaw = yaw,
                X2 = secondPoint.x,
                Y2 = secondPoint.y,
                Z2 = secondPoint.z,
                OrderKind = orderKind,
                UnitIds = unitIds ?? Array.Empty<uint>(),
                Flags = flags,
            };
            manager.Client.Send(message, Channel.Reliable);
        }
        catch (Exception exception)
        {
            CommanderPlugin.Log.LogWarning($"Commander intent send failed: {exception.Message}");
        }
    }

    /// <summary>The faction of the player behind a connection, or null for a spectator or a player not in a faction.</summary>
    internal static FactionHQ? PeerHq(INetworkPlayer? networkPlayer)
    {
        if (networkPlayer == null)
        {
            return null;
        }

        return networkPlayer!.TryGetPlayer<Player>(out Player player) && player != null ? player.HQ : null;
    }

    /// <summary>Drops the per-session handler state. A new session reinstalls its handlers on the next tick.</summary>
    internal static void ResetSession()
    {
        serverHandlerRegistered = false;
        clientHandlerRegistered = false;
        manager = null;
    }

    private static void Send(INetworkPlayer target, CommanderSnapshotMessage message)
    {
        try
        {
            target.Send(message, Channel.Reliable);
        }
        catch (Exception exception)
        {
            CommanderPlugin.Log.LogWarning($"Commander snapshot send failed: {exception.Message}");
        }
    }

    private static void OnSnapshot(INetworkPlayer player, CommanderSnapshotMessage message)
    {
        if (message.Protocol != CommanderState.CurrentProtocol || message.State == null)
        {
            return;
        }

        CommanderStateService.ApplyReceived(message.Faction, message.State!);
    }

    private static void OnIntent(INetworkPlayer player, CommanderIntentMessage message)
    {
        if (message.Protocol != CommanderState.CurrentProtocol)
        {
            return;
        }

        CommanderStateService.HandleIntent(player, message);
    }

    private static void WriteIntent(NetworkWriter writer, CommanderIntentMessage message)
    {
        writer.WriteByte(message.Protocol);
        writer.WriteByte(message.Kind);
        writer.WriteSingle(message.Amount);
        writer.WriteString(CommanderState.Clamp(message.Text, CommanderState.MaxDefinitionName), CommanderState.MaxDefinitionName);
        writer.WriteString(CommanderState.Clamp(message.Text2, CommanderState.MaxDefinitionName), CommanderState.MaxDefinitionName);
        writer.WriteUInt32(message.UnitId);
        writer.WriteUInt32(message.TargetId);
        writer.WriteSingle(message.X);
        writer.WriteSingle(message.Y);
        writer.WriteSingle(message.Z);
        writer.WriteSingle(message.Yaw);
        writer.WriteSingle(message.X2);
        writer.WriteSingle(message.Y2);
        writer.WriteSingle(message.Z2);
        writer.WriteByte(message.OrderKind);

        // Selection-wide intents (M11-A): a bounded unit-id list, written as a length-prefixed array of ids.
        uint[] unitIds = message.UnitIds ?? Array.Empty<uint>();
        int idCount = Mathf.Min(unitIds.Length, CommanderState.MaxSelectionIds);
        writer.WriteUInt16((ushort)idCount);
        for (int i = 0; i < idCount; i++)
        {
            writer.WriteUInt32(unitIds[i]);
        }

        writer.WriteByte(message.Flags);
    }

    private static CommanderIntentMessage ReadIntent(NetworkReader reader)
    {
        var intent = new CommanderIntentMessage
        {
            Protocol = reader.ReadByte(),
            Kind = reader.ReadByte(),
            Amount = reader.ReadSingle(),
            Text = reader.ReadString(CommanderState.MaxDefinitionName),
            Text2 = reader.ReadString(CommanderState.MaxDefinitionName),
            UnitId = reader.ReadUInt32(),
            TargetId = reader.ReadUInt32(),
            X = reader.ReadSingle(),
            Y = reader.ReadSingle(),
            Z = reader.ReadSingle(),
            Yaw = reader.ReadSingle(),
            X2 = reader.ReadSingle(),
            Y2 = reader.ReadSingle(),
            Z2 = reader.ReadSingle(),
            OrderKind = reader.ReadByte(),
        };

        // Selection-wide intents (M11-A): the unit-id list and the flag byte always travel, so the reader stays in
        // step with the writer for every intent kind.
        int idCount = Mathf.Min((int)reader.ReadUInt16(), CommanderState.MaxSelectionIds);
        uint[] unitIds = idCount > 0 ? new uint[idCount] : System.Array.Empty<uint>();
        for (int i = 0; i < idCount; i++)
        {
            unitIds[i] = reader.ReadUInt32();
        }

        intent.UnitIds = unitIds;
        intent.Flags = reader.ReadByte();
        return intent;
    }

    private static void WriteSnapshot(NetworkWriter writer, CommanderSnapshotMessage message)
    {
        writer.WriteByte(message.Protocol);
        writer.WriteString(CommanderState.Clamp(message.Faction, CommanderState.MaxFactionName), CommanderState.MaxFactionName);

        CommanderState? state = message.State;
        writer.WriteBoolean(state != null);
        if (state == null)
        {
            return;
        }

        writer.WriteUInt32(state!.OwnerPlayerId);
        writer.WriteString(CommanderState.Clamp(state.OwnerName, CommanderState.MaxOwnerName), CommanderState.MaxOwnerName);
        writer.WriteSingle(state.Cash);
        writer.WriteSingle(state.CommanderScore);
        writer.WriteInt32(state.ReserveTotal);
        writer.WriteInt32(state.ActiveUnitCount);
        writer.WriteInt32(state.BuildingCount);
        writer.WriteInt32(state.Revision);

        int transactionCount = Mathf.Min(state.Transactions.Count, CommanderState.MaxTransactions);
        writer.WriteByte((byte)transactionCount);
        for (int i = 0; i < transactionCount; i++)
        {
            CommanderTransactionEntry entry = state.Transactions[i];
            writer.WriteSingle(entry.Amount);
            writer.WriteString(
                CommanderState.Clamp(entry.Text, CommanderState.MaxTransactionTextLength),
                CommanderState.MaxTransactionTextLength);
        }

        int reserveCount = Mathf.Min(state.Reserve.Count, CommanderState.MaxReserveEntries);
        writer.WriteUInt16((ushort)reserveCount);
        for (int i = 0; i < reserveCount; i++)
        {
            CommanderReserveEntry entry = state.Reserve[i];
            writer.WriteString(CommanderState.Clamp(entry.Definition, CommanderState.MaxDefinitionName), CommanderState.MaxDefinitionName);
            writer.WriteInt32(entry.Count);
            writer.WriteSingle(entry.Paid);
        }

        int ownedCount = Mathf.Min(state.OwnedUnits.Count, CommanderState.MaxOwnedUnits);
        writer.WriteUInt16((ushort)ownedCount);
        for (int i = 0; i < ownedCount; i++)
        {
            CommanderOwnedUnitEntry entry = state.OwnedUnits[i];
            writer.WriteUInt32(entry.UnitId);
            writer.WriteString(CommanderState.Clamp(entry.Definition, CommanderState.MaxDefinitionName), CommanderState.MaxDefinitionName);
            writer.WriteSingle(entry.Paid);
        }

        int buildingCount = Mathf.Min(state.OwnedBuildings.Count, CommanderState.MaxOwnedBuildings);
        writer.WriteUInt16((ushort)buildingCount);
        for (int i = 0; i < buildingCount; i++)
        {
            CommanderOwnedBuildingEntry entry = state.OwnedBuildings[i];
            writer.WriteUInt32(entry.BuildingId);
            writer.WriteString(CommanderState.Clamp(entry.Definition, CommanderState.MaxDefinitionName), CommanderState.MaxDefinitionName);
            writer.WriteSingle(entry.Paid);
        }

        int factoryCount = Mathf.Min(state.Factories.Count, CommanderState.MaxFactoryEntries);
        writer.WriteUInt16((ushort)factoryCount);
        for (int i = 0; i < factoryCount; i++)
        {
            CommanderFactoryEntry entry = state.Factories[i];
            writer.WriteUInt32(entry.FactoryId);
            writer.WriteString(CommanderState.Clamp(entry.ProductKey, CommanderState.MaxDefinitionName), CommanderState.MaxDefinitionName);
            writer.WriteByte((byte)((entry.IsTasked ? 1 : 0) | (entry.IsPaused ? 2 : 0)));
            writer.WriteByte(entry.PauseReason);
            writer.WriteSingle(entry.Progress);
        }

        int pendingCount = Mathf.Min(state.PendingBuilds.Count, CommanderState.MaxPendingBuilds);
        writer.WriteByte((byte)pendingCount);
        for (int i = 0; i < pendingCount; i++)
        {
            CommanderPendingBuildEntry entry = state.PendingBuilds[i];
            writer.WriteUInt32(entry.OrderId);
            writer.WriteString(CommanderState.Clamp(entry.BuildingKey, CommanderState.MaxDefinitionName), CommanderState.MaxDefinitionName);
            writer.WriteString(CommanderState.Clamp(entry.ProductKey, CommanderState.MaxDefinitionName), CommanderState.MaxDefinitionName);
            writer.WriteSingle(entry.X);
            writer.WriteSingle(entry.Y);
            writer.WriteSingle(entry.Z);
            writer.WriteSingle(entry.Yaw);
            writer.WriteSingle(entry.Cost);
            writer.WriteUInt32(entry.BuilderId);
            writer.WriteSingle(entry.Progress);
        }

        int dispenseQueueCount = Mathf.Min(state.DispenseQueues.Count, CommanderState.MaxDispenseQueues);
        writer.WriteByte((byte)dispenseQueueCount);
        for (int i = 0; i < dispenseQueueCount; i++)
        {
            CommanderDispenseQueueEntry entry = state.DispenseQueues[i];
            writer.WriteUInt32(entry.DepotOwnerUnitId);
            writer.WriteString(CommanderState.Clamp(entry.Definition, CommanderState.MaxDefinitionName), CommanderState.MaxDefinitionName);
            writer.WriteInt32(entry.Count);
        }

        int alertCount = Mathf.Min(state.Alerts.Count, CommanderState.MaxAlerts);
        writer.WriteByte((byte)alertCount);
        for (int i = 0; i < alertCount; i++)
        {
            CommanderAlertEntry entry = state.Alerts[i];
            writer.WriteUInt32(entry.AlertId);
            writer.WriteByte(entry.Kind);
            writer.WriteSingle(entry.X);
            writer.WriteSingle(entry.Y);
            writer.WriteSingle(entry.Z);
            writer.WriteString(CommanderState.Clamp(entry.Text, CommanderState.MaxAlertTextLength), CommanderState.MaxAlertTextLength);
        }

        int orderCount = Mathf.Min(state.OrderQueues.Count, CommanderState.MaxOrderQueueEntries);
        writer.WriteUInt16((ushort)orderCount);
        for (int i = 0; i < orderCount; i++)
        {
            CommanderOrderQueueEntry entry = state.OrderQueues[i];
            writer.WriteUInt32(entry.UnitId);
            writer.WriteByte(entry.Kind);
            writer.WriteSingle(entry.X);
            writer.WriteSingle(entry.Y);
            writer.WriteSingle(entry.Z);
            writer.WriteSingle(entry.Radius);
            writer.WriteUInt32(entry.TargetUnitId);
        }

        int carryCount = Mathf.Min(state.Carries.Count, CommanderState.MaxCarryEntries);
        writer.WriteUInt16((ushort)carryCount);
        for (int i = 0; i < carryCount; i++)
        {
            CommanderCarryEntry entry = state.Carries[i];
            writer.WriteUInt32(entry.HaulerUnitId);
            writer.WriteUInt32(entry.PayloadUnitId);
            writer.WriteByte(entry.Mode);
            writer.WriteByte(entry.Stage);
            writer.WriteSingle(entry.Progress);
            writer.WriteString(CommanderState.Clamp(entry.PayloadName, CommanderState.MaxDefinitionName), CommanderState.MaxDefinitionName);
        }

        int flareCount = Mathf.Min(state.Flares.Count, CommanderState.MaxFlares);
        writer.WriteByte((byte)flareCount);
        for (int i = 0; i < flareCount; i++)
        {
            CommanderFlareEntry entry = state.Flares[i];
            writer.WriteUInt32(entry.FlareId);
            writer.WriteByte(entry.Kind);
            writer.WriteSingle(entry.X);
            writer.WriteSingle(entry.Y);
            writer.WriteSingle(entry.Z);
            writer.WriteString(CommanderState.Clamp(entry.Text, CommanderState.MaxFlareTextLength), CommanderState.MaxFlareTextLength);
        }

        int removalCount = Mathf.Min(state.PendingRemovals.Count, CommanderState.MaxPendingRemovals);
        writer.WriteByte((byte)removalCount);
        for (int i = 0; i < removalCount; i++)
        {
            CommanderPendingRemovalEntry entry = state.PendingRemovals[i];
            writer.WriteUInt32(entry.UnitId);
            writer.WriteByte(entry.Kind);
            writer.WriteSingle(entry.SecondsRemaining);
        }

        int salvageCount = Mathf.Min(state.SalvagedWrecks.Count, CommanderState.MaxSalvagedWrecks);
        writer.WriteByte((byte)salvageCount);
        for (int i = 0; i < salvageCount; i++)
        {
            CommanderSalvageEntry entry = state.SalvagedWrecks[i];
            writer.WriteUInt32(entry.SalvageId);
            writer.WriteSingle(entry.X);
            writer.WriteSingle(entry.Y);
            writer.WriteSingle(entry.Z);
        }
    }

    private static CommanderSnapshotMessage ReadSnapshot(NetworkReader reader)
    {
        var message = new CommanderSnapshotMessage
        {
            Protocol = reader.ReadByte(),
            Faction = reader.ReadString(CommanderState.MaxFactionName),
        };

        if (!reader.ReadBoolean())
        {
            return message;
        }

        var state = new CommanderState
        {
            OwnerPlayerId = reader.ReadUInt32(),
            OwnerName = reader.ReadString(CommanderState.MaxOwnerName),
            Cash = reader.ReadSingle(),
            CommanderScore = reader.ReadSingle(),
            ReserveTotal = reader.ReadInt32(),
            ActiveUnitCount = reader.ReadInt32(),
            BuildingCount = reader.ReadInt32(),
            Revision = reader.ReadInt32(),
        };

        int transactionCount = Mathf.Min((int)reader.ReadByte(), CommanderState.MaxTransactions);
        for (int i = 0; i < transactionCount; i++)
        {
            state.Transactions.Add(new CommanderTransactionEntry
            {
                Amount = reader.ReadSingle(),
                Text = reader.ReadString(CommanderState.MaxTransactionTextLength),
            });
        }

        int reserveCount = Mathf.Min((int)reader.ReadUInt16(), CommanderState.MaxReserveEntries);
        for (int i = 0; i < reserveCount; i++)
        {
            state.Reserve.Add(new CommanderReserveEntry
            {
                Definition = reader.ReadString(CommanderState.MaxDefinitionName),
                Count = reader.ReadInt32(),
                Paid = reader.ReadSingle(),
            });
        }

        int ownedCount = Mathf.Min((int)reader.ReadUInt16(), CommanderState.MaxOwnedUnits);
        for (int i = 0; i < ownedCount; i++)
        {
            state.OwnedUnits.Add(new CommanderOwnedUnitEntry
            {
                UnitId = reader.ReadUInt32(),
                Definition = reader.ReadString(CommanderState.MaxDefinitionName),
                Paid = reader.ReadSingle(),
            });
        }

        int buildingCount = Mathf.Min((int)reader.ReadUInt16(), CommanderState.MaxOwnedBuildings);
        for (int i = 0; i < buildingCount; i++)
        {
            state.OwnedBuildings.Add(new CommanderOwnedBuildingEntry
            {
                BuildingId = reader.ReadUInt32(),
                Definition = reader.ReadString(CommanderState.MaxDefinitionName),
                Paid = reader.ReadSingle(),
            });
        }

        int factoryCount = Mathf.Min((int)reader.ReadUInt16(), CommanderState.MaxFactoryEntries);
        for (int i = 0; i < factoryCount; i++)
        {
            uint factoryId = reader.ReadUInt32();
            string productKey = reader.ReadString(CommanderState.MaxDefinitionName);
            byte flags = reader.ReadByte();
            byte pauseReason = reader.ReadByte();
            float progress = reader.ReadSingle();
            state.Factories.Add(new CommanderFactoryEntry
            {
                FactoryId = factoryId,
                ProductKey = productKey,
                IsTasked = (flags & 1) != 0,
                IsPaused = (flags & 2) != 0,
                PauseReason = pauseReason,
                Progress = progress,
            });
        }

        int pendingCount = Mathf.Min((int)reader.ReadByte(), CommanderState.MaxPendingBuilds);
        for (int i = 0; i < pendingCount; i++)
        {
            state.PendingBuilds.Add(new CommanderPendingBuildEntry
            {
                OrderId = reader.ReadUInt32(),
                BuildingKey = reader.ReadString(CommanderState.MaxDefinitionName),
                ProductKey = reader.ReadString(CommanderState.MaxDefinitionName),
                X = reader.ReadSingle(),
                Y = reader.ReadSingle(),
                Z = reader.ReadSingle(),
                Yaw = reader.ReadSingle(),
                Cost = reader.ReadSingle(),
                BuilderId = reader.ReadUInt32(),
                Progress = reader.ReadSingle(),
            });
        }

        int dispenseQueueCount = Mathf.Min((int)reader.ReadByte(), CommanderState.MaxDispenseQueues);
        for (int i = 0; i < dispenseQueueCount; i++)
        {
            state.DispenseQueues.Add(new CommanderDispenseQueueEntry
            {
                DepotOwnerUnitId = reader.ReadUInt32(),
                Definition = reader.ReadString(CommanderState.MaxDefinitionName),
                Count = reader.ReadInt32(),
            });
        }

        int alertCount = Mathf.Min((int)reader.ReadByte(), CommanderState.MaxAlerts);
        for (int i = 0; i < alertCount; i++)
        {
            state.Alerts.Add(new CommanderAlertEntry
            {
                AlertId = reader.ReadUInt32(),
                Kind = reader.ReadByte(),
                X = reader.ReadSingle(),
                Y = reader.ReadSingle(),
                Z = reader.ReadSingle(),
                Text = reader.ReadString(CommanderState.MaxAlertTextLength),
            });
        }

        int orderCount = Mathf.Min((int)reader.ReadUInt16(), CommanderState.MaxOrderQueueEntries);
        for (int i = 0; i < orderCount; i++)
        {
            state.OrderQueues.Add(new CommanderOrderQueueEntry
            {
                UnitId = reader.ReadUInt32(),
                Kind = reader.ReadByte(),
                X = reader.ReadSingle(),
                Y = reader.ReadSingle(),
                Z = reader.ReadSingle(),
                Radius = reader.ReadSingle(),
                TargetUnitId = reader.ReadUInt32(),
            });
        }

        int carryCount = Mathf.Min((int)reader.ReadUInt16(), CommanderState.MaxCarryEntries);
        for (int i = 0; i < carryCount; i++)
        {
            state.Carries.Add(new CommanderCarryEntry
            {
                HaulerUnitId = reader.ReadUInt32(),
                PayloadUnitId = reader.ReadUInt32(),
                Mode = reader.ReadByte(),
                Stage = reader.ReadByte(),
                Progress = reader.ReadSingle(),
                PayloadName = reader.ReadString(CommanderState.MaxDefinitionName),
            });
        }

        int flareCount = Mathf.Min((int)reader.ReadByte(), CommanderState.MaxFlares);
        for (int i = 0; i < flareCount; i++)
        {
            state.Flares.Add(new CommanderFlareEntry
            {
                FlareId = reader.ReadUInt32(),
                Kind = reader.ReadByte(),
                X = reader.ReadSingle(),
                Y = reader.ReadSingle(),
                Z = reader.ReadSingle(),
                Text = reader.ReadString(CommanderState.MaxFlareTextLength),
            });
        }

        int removalCount = Mathf.Min((int)reader.ReadByte(), CommanderState.MaxPendingRemovals);
        for (int i = 0; i < removalCount; i++)
        {
            state.PendingRemovals.Add(new CommanderPendingRemovalEntry
            {
                UnitId = reader.ReadUInt32(),
                Kind = reader.ReadByte(),
                SecondsRemaining = reader.ReadSingle(),
            });
        }

        int salvageCount = Mathf.Min((int)reader.ReadByte(), CommanderState.MaxSalvagedWrecks);
        for (int i = 0; i < salvageCount; i++)
        {
            state.SalvagedWrecks.Add(new CommanderSalvageEntry
            {
                SalvageId = reader.ReadUInt32(),
                X = reader.ReadSingle(),
                Y = reader.ReadSingle(),
                Z = reader.ReadSingle(),
            });
        }

        message.State = state;
        return message;
    }

    private static bool ResolveManager()
    {
        if (manager != null)
        {
            return true;
        }

        if (!NetworkManagerNuclearOption.IsLoaded)
        {
            return false;
        }

        try
        {
            manager = NetworkManagerNuclearOption.i;
        }
        catch (Exception)
        {
            return false;
        }

        return manager != null;
    }

    private static void SetWriter<T>(Action<NetworkWriter, T> write)
    {
        PropertyInfo? property = typeof(Writer<T>).GetProperty("Write", BindingFlags.Public | BindingFlags.Static);
        MethodInfo? setter = property?.GetSetMethod(true);
        if (setter == null)
        {
            throw new MissingMethodException($"Writer<{typeof(T).Name}>.Write");
        }

        setter.Invoke(null, new object[] { write });
    }

    private static void SetReader<T>(Func<NetworkReader, T> read)
    {
        PropertyInfo? property = typeof(Reader<T>).GetProperty("Read", BindingFlags.Public | BindingFlags.Static);
        MethodInfo? setter = property?.GetSetMethod(true);
        if (setter == null)
        {
            throw new MissingMethodException($"Reader<{typeof(T).Name}>.Read");
        }

        setter.Invoke(null, new object[] { read });
    }
}
