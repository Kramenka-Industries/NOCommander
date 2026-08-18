using BepInEx.Configuration;
using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

internal static class CommanderSettings
{
    private static ConfigFile? config;
    private static readonly Dictionary<string, ConfigEntryBase> entries = new();

    internal static float UiScale { get; set; } = 1.5f;
    internal static bool ModEnabled { get => Get("General", "Enabled", true); set => Set("General", "Enabled", value); }
    internal static bool LimitToFactoryVehicles { get => Get("Gameplay", "LimitToFactoryVehicles", false); set => Set("Gameplay", "LimitToFactoryVehicles", value); }
    internal static bool ShowCommandButton { get => Get("UI", "ShowCommandButton", true); set => Set("UI", "ShowCommandButton", value); }
    internal static bool ShowFactionMoney { get => Get("UI", "ShowFactionMoney", true); set => Set("UI", "ShowFactionMoney", value); }
    internal static bool ShowTacticalMap { get => Get("UI", "ShowTacticalMap", true); set => Set("UI", "ShowTacticalMap", value); }
    internal static bool ShowSelectionBar { get => Get("UI", "ShowSelectionBar", true); set => Set("UI", "ShowSelectionBar", value); }
    internal static bool ShowPinnedUnits { get => Get("UI", "ShowPinnedUnits", true); set => Set("UI", "ShowPinnedUnits", value); }
    internal static bool ShowUnitSystems { get => Get("UI", "ShowUnitSystems", true); set => Set("UI", "ShowUnitSystems", value); }
    internal static bool ShowDepotUi { get => Get("UI", "ShowDepotUi", true); set => Set("UI", "ShowDepotUi", value); }
    internal static bool ShowSupplyUi { get => Get("UI", "ShowSupplyUi", true); set => Set("UI", "ShowSupplyUi", value); }
    internal static bool ShowAirCommandUi { get => Get("UI", "ShowAirCommandUi", true); set => Set("UI", "ShowAirCommandUi", value); }
    internal static bool ShowNavalUi { get => Get("UI", "ShowNavalUi", true); set => Set("UI", "ShowNavalUi", value); }
    internal static bool ShowSamAnalyzerUi { get => Get("UI", "ShowSamAnalyzerUi", true); set => Set("UI", "ShowSamAnalyzerUi", value); }
    internal static bool ShowWorldMarkers { get => Get("UI", "ShowWorldMarkers", true); set => Set("UI", "ShowWorldMarkers", value); }
    internal static float LineThickness { get => Get("UI", "LineThickness", 8f); set => Set("UI", "LineThickness", value); }

    internal static float MoveSpacing { get => Get("Controls", "MoveSpacing", 50f); set => Set("Controls", "MoveSpacing", value); }
    internal static string MoveFormation { get => Get("Controls", "MoveFormation", "Circular"); set => Set("Controls", "MoveFormation", value); }
    internal static int SamScanQueriesPerFrame { get => Get("SAM Analyzer", "RaycastsPerFrame", 64); set => Set("SAM Analyzer", "RaycastsPerFrame", value); }

    internal static KeyboardShortcut PrimaryAction { get => GetShortcut("PrimaryAction", KeyCode.Mouse0, "Select units and place world targets."); set => Set("Keybinds", "PrimaryAction", value); }
    internal static KeyboardShortcut SecondaryAction { get => GetShortcut("SecondaryAction", KeyCode.Mouse1, "Issue move orders."); set => Set("Keybinds", "SecondaryAction", value); }
    internal static KeyboardShortcut AddToSelection { get => GetShortcut("AddToSelection", KeyCode.LeftShift, "Hold while selecting to add units."); set => Set("Keybinds", "AddToSelection", value); }
    internal static KeyboardShortcut RepeatDeployment { get => GetShortcut("RepeatDeployment", KeyCode.LeftShift, "Hold while placing a supply target to repeat the deployment."); set => Set("Keybinds", "RepeatDeployment", value); }
    internal static KeyboardShortcut DeleteUnitModifier { get => GetShortcut("DeleteUnitModifier", KeyCode.LeftAlt, "Hold to turn PIN into DEL."); set => Set("Keybinds", "DeleteUnitModifier", value); }
    internal static KeyboardShortcut CameraCenterFollow { get => GetShortcut("CameraCenterFollow", KeyCode.Space, "Tap to center; hold to center and follow."); set => Set("Keybinds", "CameraCenterFollow", value); }
    internal static KeyboardShortcut ToggleUi { get => GetShortcut("ToggleUi", KeyCode.H, "Cycle visible, Commander UI hidden, and all UI hidden."); set => Set("Keybinds", "ToggleUi", value); }
    internal static KeyboardShortcut CameraForward { get => GetShortcut("CameraForward", KeyCode.W, "Move the Commander camera forward."); set => Set("Keybinds", "CameraForward", value); }
    internal static KeyboardShortcut CameraBackward { get => GetShortcut("CameraBackward", KeyCode.S, "Move the Commander camera backward."); set => Set("Keybinds", "CameraBackward", value); }
    internal static KeyboardShortcut CameraLeft { get => GetShortcut("CameraLeft", KeyCode.A, "Move the Commander camera left."); set => Set("Keybinds", "CameraLeft", value); }
    internal static KeyboardShortcut CameraRight { get => GetShortcut("CameraRight", KeyCode.D, "Move the Commander camera right."); set => Set("Keybinds", "CameraRight", value); }
    internal static KeyboardShortcut CameraUp { get => GetShortcut("CameraUp", KeyCode.Q, "Move the Commander camera upward."); set => Set("Keybinds", "CameraUp", value); }
    internal static KeyboardShortcut CameraDown { get => GetShortcut("CameraDown", KeyCode.E, "Move the Commander camera downward."); set => Set("Keybinds", "CameraDown", value); }
    internal static KeyboardShortcut CameraFreeLook { get => GetShortcut("CameraFreeLook", KeyCode.Mouse2, "Hold while moving the mouse to look around in Commander mode."); set => Set("Keybinds", "CameraFreeLook", value); }
    internal static KeyboardShortcut CameraBoost { get => GetShortcut("CameraBoost", KeyCode.LeftShift, "Hold for faster Commander camera movement."); set => Set("Keybinds", "CameraBoost", value); }

    internal static string AirCommandMode { get => Get("Air Command", "MissionMode", "AirGuard"); set => Set("Air Command", "MissionMode", value); }
    internal static string AirLoadoutBalance { get => Get("Air Command", "LoadoutBalance", "Primary"); set => Set("Air Command", "LoadoutBalance", value); }
    internal static float AirTargetAltitude { get => Get("Air Command", "TargetAltitude", 0f); set => Set("Air Command", "TargetAltitude", value); }
    internal static bool AirGuardTargetOrdnance { get => Get("Air Command", "AirGuardTargetOrdnance", false); set => Set("Air Command", "AirGuardTargetOrdnance", value); }
    internal static bool AradSaturationAttack { get => Get("Air Command", "AradSaturationAttack", false); set => Set("Air Command", "AradSaturationAttack", value); }
    internal static bool AirIncludeInternalCannons { get => Get("Air Command", "IncludeInternalCannons", true); set => Set("Air Command", "IncludeInternalCannons", value); }
    internal static float AwacsRadiusKm { get => Get("Air Command", "AwacsRadiusKm", 60f); set => Set("Air Command", "AwacsRadiusKm", value); }
    internal static float CasRadiusKm { get => Get("Air Command", "CasRadiusKm", 20f); set => Set("Air Command", "CasRadiusKm", value); }
    internal static float AirGuardRadiusKm { get => Get("Air Command", "AirGuardRadiusKm", 30f); set => Set("Air Command", "AirGuardRadiusKm", value); }
    internal static float AradRadiusKm { get => Get("Air Command", "AradRadiusKm", 50f); set => Set("Air Command", "AradRadiusKm", value); }
    internal static float StrikeRadiusKm { get => Get("Air Command", "StrikeRadiusKm", 80f); set => Set("Air Command", "StrikeRadiusKm", value); }

    internal static bool SpawnCostEnabled { get => Get("Balance.VehicleSpawn", "Enabled", true); set => Set("Balance.VehicleSpawn", "Enabled", value); }
    internal static float SpawnCostMultiplier { get => Get("Balance.VehicleSpawn", "CostMultiplier", 1.0f); set => Set("Balance.VehicleSpawn", "CostMultiplier", value); }
    internal static float SpawnCostOverride { get => Get("Balance.VehicleSpawn", "CostOverride", -1f); set => Set("Balance.VehicleSpawn", "CostOverride", value); }

    internal static bool AirCooldownEnabled { get => Get("Balance.AirCommand", "CooldownEnabled", true); set => Set("Balance.AirCommand", "CooldownEnabled", value); }
    internal static float CasCooldownSeconds { get => Get("Balance.AirCommand", "CasCooldownSeconds", 180f); set => Set("Balance.AirCommand", "CasCooldownSeconds", value); }
    internal static float AirGuardCooldownSeconds { get => Get("Balance.AirCommand", "AirGuardCooldownSeconds", 120f); set => Set("Balance.AirCommand", "AirGuardCooldownSeconds", value); }
    internal static float AradCooldownSeconds { get => Get("Balance.AirCommand", "AradCooldownSeconds", 240f); set => Set("Balance.AirCommand", "AradCooldownSeconds", value); }
    internal static float StrikeCooldownSeconds { get => Get("Balance.AirCommand", "StrikeCooldownSeconds", 300f); set => Set("Balance.AirCommand", "StrikeCooldownSeconds", value); }
    internal static float AwacsCooldownSeconds { get => Get("Balance.AirCommand", "AwacsCooldownSeconds", 180f); set => Set("Balance.AirCommand", "AwacsCooldownSeconds", value); }

    internal static float AmmoLowThresholdPercent { get => Get("Balance.Supply", "AmmoLowThresholdPercent", 0.3f); set => Set("Balance.Supply", "AmmoLowThresholdPercent", value); }
    internal static bool AutoResupplyEnabled { get => Get("Balance.Supply", "AutoResupplyEnabled", true); set => Set("Balance.Supply", "AutoResupplyEnabled", value); }
    internal static float ResupplyCooldownSeconds { get => Get("Balance.Supply", "ResupplyCooldownSeconds", 60f); set => Set("Balance.Supply", "ResupplyCooldownSeconds", value); }

    internal static bool ConstructionTimeScalingEnabled { get => Get("Balance.SAMConstruction", "TimeScalingEnabled", true); set => Set("Balance.SAMConstruction", "TimeScalingEnabled", value); }
    internal static float BaseConstructionDuration { get => Get("Balance.SAMConstruction", "BaseDuration", 30f); set => Set("Balance.SAMConstruction", "BaseDuration", value); }
    internal static float TerrainDifficultyMultiplierMax { get => Get("Balance.SAMConstruction", "TerrainDifficultyMax", 2.0f); set => Set("Balance.SAMConstruction", "TerrainDifficultyMax", value); }
    internal static float DistanceDifficultyMultiplierMax { get => Get("Balance.SAMConstruction", "DistanceDifficultyMax", 1.5f); set => Set("Balance.SAMConstruction", "DistanceDifficultyMax", value); }
    internal static bool ConstructionVulnerabilityEnabled { get => Get("Balance.SAMConstruction", "VulnerabilityEnabled", true); set => Set("Balance.SAMConstruction", "VulnerabilityEnabled", value); }

    internal static bool FogOfWarEnabled { get => Get("Balance.Information", "FogOfWarEnabled", true); set => Set("Balance.Information", "FogOfWarEnabled", value); }
    internal static float IntelDecaySeconds { get => Get("Balance.Information", "IntelDecaySeconds", 30f); set => Set("Balance.Information", "IntelDecaySeconds", value); }
    internal static bool TacticalMapFogEnabled { get => Get("Balance.Information", "TacticalMapFogEnabled", true); set => Set("Balance.Information", "TacticalMapFogEnabled", value); }
    internal static bool CoverageOverlayRequiresActiveRadar { get => Get("Balance.Information", "CoverageOverlayRequiresActiveRadar", true); set => Set("Balance.Information", "CoverageOverlayRequiresActiveRadar", value); }
    internal static float MaxFreeCameraAltitude { get => Get("Balance.Information", "MaxFreeCameraAltitude", 15000f); set => Set("Balance.Information", "MaxFreeCameraAltitude", value); }

    internal static void Initialize(ConfigFile configFile)
    {
        config = configFile;
        _ = ModEnabled;
        _ = LimitToFactoryVehicles;
        _ = ShowCommandButton;
        _ = PrimaryAction;
        _ = SecondaryAction;
        _ = AddToSelection;
        _ = RepeatDeployment;
        _ = DeleteUnitModifier;
        _ = CameraCenterFollow;
        _ = ToggleUi;
        _ = CameraForward;
        _ = CameraBackward;
        _ = CameraLeft;
        _ = CameraRight;
        _ = CameraUp;
        _ = CameraDown;
        _ = CameraFreeLook;
        _ = CameraBoost;
        _ = SamScanQueriesPerFrame;
        _ = AirCommandMode;
        _ = AwacsRadiusKm;
        _ = CasRadiusKm;
        _ = AirGuardRadiusKm;
        _ = AradRadiusKm;
        _ = StrikeRadiusKm;
        _ = SpawnCostEnabled;
        _ = SpawnCostMultiplier;
        _ = SpawnCostOverride;
        _ = AirCooldownEnabled;
        _ = CasCooldownSeconds;
        _ = AirGuardCooldownSeconds;
        _ = AradCooldownSeconds;
        _ = StrikeCooldownSeconds;
        _ = AwacsCooldownSeconds;
        _ = AmmoLowThresholdPercent;
        _ = AutoResupplyEnabled;
        _ = ResupplyCooldownSeconds;
        _ = ConstructionTimeScalingEnabled;
        _ = BaseConstructionDuration;
        _ = TerrainDifficultyMultiplierMax;
        _ = DistanceDifficultyMultiplierMax;
        _ = ConstructionVulnerabilityEnabled;
        _ = FogOfWarEnabled;
        _ = IntelDecaySeconds;
        _ = TacticalMapFogEnabled;
        _ = CoverageOverlayRequiresActiveRadar;
        _ = MaxFreeCameraAltitude;
    }

    private static KeyboardShortcut GetShortcut(string key, KeyCode defaultKey, string description)
    {
        if (config == null) return new KeyboardShortcut(defaultKey);
        string lookup = "Keybinds/" + key;
        if (entries.TryGetValue(lookup, out ConfigEntryBase existing))
        {
            return ((ConfigEntry<KeyboardShortcut>)existing).Value;
        }

        ConfigEntry<KeyboardShortcut> created = config.Bind(
            "Keybinds",
            key,
            new KeyboardShortcut(defaultKey),
            new ConfigDescription(description + " Set the main key to None to disable it."));
        entries.Add(lookup, created);
        return created.Value;
    }

    private static T Get<T>(string section, string key, T defaultValue)
    {
        ConfigEntry<T>? entry = GetEntry(section, key, defaultValue);
        return entry == null ? defaultValue : entry.Value;
    }

    private static void Set<T>(string section, string key, T value)
    {
        ConfigEntry<T>? entry = GetEntry(section, key, value);
        if (entry != null) entry.Value = value;
    }

    private static ConfigEntry<T>? GetEntry<T>(string section, string key, T defaultValue)
    {
        if (config == null) return null;
        string lookup = section + "/" + key;
        if (entries.TryGetValue(lookup, out ConfigEntryBase existing)) return (ConfigEntry<T>)existing;
        ConfigEntry<T> created = config.Bind(section, key, defaultValue);
        entries.Add(lookup, created);
        return created;
    }
}
