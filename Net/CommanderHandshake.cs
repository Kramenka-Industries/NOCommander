using System;
using System.Collections.Generic;
using Mirage;
using NuclearOption.Chat;
using NuclearOption.ModdingApi;
using NuclearOption.Networking;
using NuclearOption.SavedMission;

namespace NuclearOptionCommander;

/// <summary>
/// Tells the server which clients run this mod, so a snapshot is never sent to a peer that cannot read it (D24,
/// the pattern the sibling nocampaign mod proves in this ecosystem). The server registers a chat command at plugin
/// load; the game syncs its descriptor to every client, so seeing the descriptor is the client's proof the server
/// runs the mod. A modded client then sends one <see cref="CommanderHelloMessage"/> directly over the connection,
/// which is safe for spectators too: the chat command path itself disconnects a sender without a normal Player, so
/// it is not used for the announcement. A host player is served its own state directly and never says hello.
/// </summary>
internal static class CommanderHandshake
{
    internal const string CommandName = "nocommander";

    internal sealed class Peer
    {
        internal INetworkPlayer? Player;
        internal byte Protocol;
    }

    private static readonly List<Peer> peers = new();
    private static bool registered;
    private static bool helloSent;
    private static Mission? helloMission;
    private static bool loggedFailure;
    private static bool serverHandlerRegistered;
    private static NetworkManagerNuclearOption? manager;

    /// <summary>The modded clients on this server. Faction is read from the connection when sending.</summary>
    internal static IList<Peer> Peers => peers;

    /// <summary>Registers the server chat command once at plugin load, before any session starts.</summary>
    internal static void RegisterCommand()
    {
        if (registered)
        {
            return;
        }

        try
        {
            registered = ChatCommands.RegisterServerCommand(
                CommandName,
                "Nuclear Option Commander state sync (automatic)",
                OnCommand,
                null,
                PermissionLevel.Player,
                null);
            if (!registered)
            {
                CommanderPlugin.Log.LogWarning(
                    $"Chat command '/{CommandName}' is already taken: Commander state sync to clients is off.");
            }
        }
        catch (Exception exception)
        {
            CommanderPlugin.Log.LogWarning($"Commander handshake unavailable: {exception.Message}");
        }
    }

    /// <summary>Server: installs the hello handler per session. Client: sends the one hello per mission.</summary>
    internal static void Tick()
    {
        if (!CommanderStateService.Active || !ResolveManager())
        {
            return;
        }

        if (manager!.Server != null)
        {
            if (manager.Server.Active)
            {
                if (!serverHandlerRegistered)
                {
                    serverHandlerRegistered = CommanderNet.EnsureServerHelloHandler(manager.Server.MessageHandler);
                }
            }
            else
            {
                serverHandlerRegistered = false;
                if (peers.Count > 0)
                {
                    peers.Clear();
                }
            }
        }

        if (manager.Client == null || !manager.Client.Active)
        {
            helloSent = false;
            helloMission = null;
            return;
        }

        // A host player is given its state by the service directly, so it never needs the round trip.
        if (manager.Server != null && manager.Server.Active)
        {
            return;
        }

        if (!registered)
        {
            return;
        }

        Mission? mission = MissionManager.CurrentMission;
        if (!ReferenceEquals(mission, helloMission))
        {
            helloMission = mission;
            helloSent = false;
        }

        if (helloSent || mission == null || !MissionManager.IsRunning)
        {
            return;
        }

        try
        {
            ChatCommandManager? chat = NetworkSceneSingleton<ChatCommandManager>.i;
            if (chat == null)
            {
                return;
            }

            if (!chat.TryGetServerCommandDescriptor(CommandName, out ChatCommandDescriptor _))
            {
                return;
            }

            INetworkPlayer? server = manager.Client.Player;
            if (server == null || !server.IsConnected)
            {
                return;
            }

            helloSent = true;
            server.Send(new CommanderHelloMessage { Protocol = CommanderState.CurrentProtocol }, Channel.Reliable);
        }
        catch (Exception exception)
        {
            if (!loggedFailure)
            {
                loggedFailure = true;
                CommanderPlugin.Log.LogWarning($"Commander hello failed: {exception.Message}");
            }
        }
    }

    /// <summary>Server side: a modded client said it can read Commander state.</summary>
    internal static void OnHello(INetworkPlayer player, CommanderHelloMessage message)
    {
        try
        {
            if (player == null || !CommanderStateService.Active)
            {
                return;
            }

            if (message.Protocol != CommanderState.CurrentProtocol)
            {
                return;
            }

            Peer peer = Record(player, message.Protocol);
            if (peer.Player == null)
            {
                return;
            }

            CommanderStateService.SendCurrentTo(peer.Player);
        }
        catch (Exception exception)
        {
            LogOnce("Commander handshake handler failed", exception);
        }
    }

    /// <summary>A player ran the command by hand: same as a hello, at the current protocol.</summary>
    private static ChatCommandResult OnCommand(ChatCommandRequest request)
    {
        try
        {
            if (request != null && request.IsServer)
            {
                Player? player = request.Sender.GetInternalPlayer();
                INetworkPlayer? owner = player != null ? player.Owner : null;
                if (owner != null)
                {
                    Peer peer = Record(owner, CommanderState.CurrentProtocol);
                    if (peer.Player != null)
                    {
                        CommanderStateService.SendCurrentTo(peer.Player);
                    }
                }
            }
        }
        catch (Exception exception)
        {
            LogOnce("Commander handshake command failed", exception);
        }

        return ChatCommandResult.Ok();
    }

    private static Peer Record(INetworkPlayer owner, byte protocol)
    {
        for (int i = 0; i < peers.Count; i++)
        {
            if (ReferenceEquals(peers[i].Player, owner))
            {
                peers[i].Protocol = protocol;
                return peers[i];
            }
        }

        var peer = new Peer();
        peer.Player = owner;
        peer.Protocol = protocol;
        peers.Add(peer);
        return peer;
    }

    /// <summary>Drops every known peer and the per-session handler flags. Called when a mission ends or changes.</summary>
    internal static void Reset()
    {
        peers.Clear();
        helloSent = false;
        helloMission = null;
        serverHandlerRegistered = false;
        manager = null;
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

    private static void LogOnce(string what, Exception exception)
    {
        if (loggedFailure)
        {
            return;
        }

        loggedFailure = true;
        CommanderPlugin.Log.LogWarning($"{what}: {exception.Message}");
    }
}
