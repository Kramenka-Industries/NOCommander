using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace NuclearOptionCommander;

[BepInPlugin(PluginInfo.Guid, PluginInfo.Name, PluginInfo.Version)]
public sealed class CommanderPlugin : BaseUnityPlugin
{
    internal static CommanderPlugin? Instance { get; private set; }
    internal static ManualLogSource Log => Instance!.Logger;
    internal bool IsCommanderModeActive => modeController != null && modeController.IsActive;

    private Harmony? harmony;
    private CommanderModeController? modeController;

    private void Awake()
    {
        Instance = this;
        CommanderSettings.Initialize(Config);
        if (!CommanderSettings.ModEnabled)
        {
            Logger.LogInfo($"{PluginInfo.Name} {PluginInfo.Version} is disabled in configuration. No patches were installed.");
            return;
        }
        harmony = new Harmony(PluginInfo.Guid);
        harmony.PatchAll();

        // The chat command descriptor must exist before any session starts, so a modded client can see that this
        // server runs the mod; the message ids follow immediately (D24).
        CommanderHandshake.RegisterCommand();
        CommanderNet.Register();

        modeController = gameObject.AddComponent<CommanderModeController>();
        gameObject.AddComponent<CommanderDebugPatch>();
        Logger.LogInfo($"{PluginInfo.Name} {PluginInfo.Version} loaded");
    }

    private void OnDestroy()
    {
        CommanderStateService.ResetSession();

        if (harmony != null)
        {
            harmony.UnpatchSelf();
            harmony = null;
        }

        Instance = null;
    }
}
