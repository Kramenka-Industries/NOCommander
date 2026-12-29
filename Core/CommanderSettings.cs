using BepInEx.Configuration;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NuclearOptionCommander;

internal static class CommanderSettings
{
    private static ConfigFile? config;
    private static readonly Dictionary<string, ConfigEntryBase> entries = new();

    internal static float UiScale { get; set; } = 1.5f;
    internal static bool ModEnabled { get => Get("General", "Enabled", true); set => Set("General", "Enabled", value); }
    // Multiplier on top of the automatic resolution preset (CommanderUiScale.DisplayScale). 2 doubles the
    // whole HUD including its text, because everything is drawn through one GUI.matrix scale.
    internal static float HudScale { get => Get("UI", "HudScale", 2f); set => Set("UI", "HudScale", value); }
    // Core mode (off by default): the pre-M11 gate that restricted the docked HUD, the tactical map, radar, spawn and
    // naval features to a mission allowlist. Off means every mission - campaign missions included - gets the full
    // set; turning it on brings the old behaviour back (only the top bar and the CMD launcher).
    internal static bool CoreModeOnly { get => Get("General", "CoreModeOnly", false); set => Set("General", "CoreModeOnly", value); }
    internal static bool ShowTacticalMap { get => Get("UI", "ShowTacticalMap", true); set => Set("UI", "ShowTacticalMap", value); }
    internal static bool ShowNavalUi { get => Get("UI", "ShowNavalUi", true); set => Set("UI", "ShowNavalUi", value); }
    internal static bool ShowWorldMarkers { get => Get("UI", "ShowWorldMarkers", true); set => Set("UI", "ShowWorldMarkers", value); }
    internal static float LineThickness { get => Get("UI", "LineThickness", 8f); set => Set("UI", "LineThickness", value); }

    internal static float MoveSpacing { get => Get("Controls", "MoveSpacing", 50f); set => Set("Controls", "MoveSpacing", value); }
    internal static string MoveFormation { get => Get("Controls", "MoveFormation", "Circular"); set => Set("Controls", "MoveFormation", value); }

    // RTS fixed-perspective camera (UI-4). WASD and edge scroll pan, the wheel zooms along the cursor ray,
    // middle-mouse drag pans, and Ctrl+middle drag orbits the ground point under the screen centre at a fixed pitch.
    internal static bool EdgeScrollEnabled { get => Get("Controls", "EdgeScrollEnabled", true); set => Set("Controls", "EdgeScrollEnabled", value); }
    internal static float CameraPanSpeedMultiplier { get => Get("Controls", "CameraPanSpeedMultiplier", 15f); set => Set("Controls", "CameraPanSpeedMultiplier", value); }
    internal static float EdgeScrollMarginPixels { get => Get("Controls", "EdgeScrollMarginPixels", 12f); set => Set("Controls", "EdgeScrollMarginPixels", value); }
    internal static float CameraZoomStep { get => Get("Controls", "CameraZoomStep", 0.18f); set => Set("Controls", "CameraZoomStep", value); }
    // M11-W (mouse schema, D50): the wheel alone scrolls (zooms); held with this modifier it tilts the camera
    // between the flat view and the birds-eye one. The wheel must never select a unit any more, so the old
    // "hover a unit + wheel enters the follow camera" is gone (the map FOLLOW cell and Space still enter it).
    internal static KeyboardShortcut CameraTiltModifier { get => GetShortcut("CameraTiltModifier", KeyCode.LeftAlt, "Hold with the mouse wheel to tilt the Commander camera."); set => Set("Keybinds", "CameraTiltModifier", value); }
    internal static float CameraTiltStepDegrees { get => Get("Controls", "CameraTiltStepDegrees", 2.5f); set => Set("Controls", "CameraTiltStepDegrees", value); }

    // Repair pace of a structure the base game's own prefab never marked repairable (M11-V revision, O34): the base
    // game heals repairRate / repairTime health per 5 s pass, so 1 is 5 health per pass at the default rate.
    internal static float StructureRepairTimeSeconds { get => Get("Balance.Construction", "StructureRepairTimeSeconds", 1f); set => Set("Balance.Construction", "StructureRepairTimeSeconds", value); }
    internal static float CameraMinAltitude { get => Get("Controls", "CameraMinAltitude", 120f); set => Set("Controls", "CameraMinAltitude", value); }
    internal static float CameraMaxAltitude { get => Get("Controls", "CameraMaxAltitude", 4500f); set => Set("Controls", "CameraMaxAltitude", value); }

    internal static KeyboardShortcut PrimaryAction { get => GetShortcut("PrimaryAction", KeyCode.Mouse0, "Select units and place world targets."); set => Set("Keybinds", "PrimaryAction", value); }
    internal static KeyboardShortcut SecondaryAction { get => GetShortcut("SecondaryAction", KeyCode.Mouse1, "Issue move orders."); set => Set("Keybinds", "SecondaryAction", value); }
    internal static KeyboardShortcut AddToSelection { get => GetShortcut("AddToSelection", KeyCode.LeftShift, "Hold while selecting to add units."); set => Set("Keybinds", "AddToSelection", value); }
    internal static KeyboardShortcut CameraCenterFollow { get => GetShortcut("CameraCenterFollow", KeyCode.Space, "Tap to center; hold to center and follow."); set => Set("Keybinds", "CameraCenterFollow", value); }
    internal static KeyboardShortcut ToggleUi { get => GetShortcut("ToggleUi", KeyCode.U, "Cycle visible, Commander UI hidden, and all UI hidden."); set => Set("Keybinds", "ToggleUi", value); }
    internal static KeyboardShortcut CameraForward { get => GetShortcut("CameraForward", KeyCode.W, "Pan the Commander camera forward."); set => Set("Keybinds", "CameraForward", value); }
    internal static KeyboardShortcut CameraBackward { get => GetShortcut("CameraBackward", KeyCode.S, "Pan the Commander camera backward."); set => Set("Keybinds", "CameraBackward", value); }
    internal static KeyboardShortcut CameraLeft { get => GetShortcut("CameraLeft", KeyCode.A, "Pan the Commander camera left."); set => Set("Keybinds", "CameraLeft", value); }
    internal static KeyboardShortcut CameraRight { get => GetShortcut("CameraRight", KeyCode.D, "Pan the Commander camera right."); set => Set("Keybinds", "CameraRight", value); }

    // The arrows pan as well as WASD (M11-C, D41: the schema says "WASD/arrows to pan"). KeyboardShortcut carries one
    // main key per entry, so the arrows are their own bindings instead of a modifier on the WASD ones.
    internal static KeyboardShortcut CameraForwardAlt { get => GetShortcut("CameraForwardAlt", KeyCode.UpArrow, "Pan the Commander camera forward (arrow)."); set => Set("Keybinds", "CameraForwardAlt", value); }
    internal static KeyboardShortcut CameraBackwardAlt { get => GetShortcut("CameraBackwardAlt", KeyCode.DownArrow, "Pan the Commander camera backward (arrow)."); set => Set("Keybinds", "CameraBackwardAlt", value); }
    internal static KeyboardShortcut CameraLeftAlt { get => GetShortcut("CameraLeftAlt", KeyCode.LeftArrow, "Pan the Commander camera left (arrow)."); set => Set("Keybinds", "CameraLeftAlt", value); }
    internal static KeyboardShortcut CameraRightAlt { get => GetShortcut("CameraRightAlt", KeyCode.RightArrow, "Pan the Commander camera right (arrow)."); set => Set("Keybinds", "CameraRightAlt", value); }
    internal static KeyboardShortcut CameraRotateLeft { get => GetShortcut("CameraRotateLeft", KeyCode.None, "Rotate the Commander camera left (also middle drag)."); set => Set("Keybinds", "CameraRotateLeft", value); }
    internal static KeyboardShortcut CameraRotateRight { get => GetShortcut("CameraRotateRight", KeyCode.None, "Rotate the Commander camera right (also middle drag)."); set => Set("Keybinds", "CameraRotateRight", value); }
    // Middle drag rotates (M11-C, D41). The old drag-pan binding is gone: keys and the screen border pan.
    internal static KeyboardShortcut CameraRotateDrag { get => GetShortcut("CameraRotateDrag", KeyCode.Mouse2, "Hold and drag to rotate the Commander camera."); set => Set("Keybinds", "CameraRotateDrag", value); }
    internal static KeyboardShortcut CameraFreeLook { get => GetShortcut("CameraFreeLook", KeyCode.Mouse2, "Hold with the modifier while moving the mouse to look around in Commander mode.", KeyCode.LeftAlt); set => Set("Keybinds", "CameraFreeLook", value); }
    internal static KeyboardShortcut CameraBoost { get => GetShortcut("CameraBoost", KeyCode.LeftShift, "Hold for faster Commander camera movement."); set => Set("Keybinds", "CameraBoost", value); }
    // The build menu key (M12-D, O38): a real global binding, so the build sidebar opens with no selection at all
    // (the card's BUILD cell keeps its badge for a selected builder, and the card is hidden otherwise).
    internal static KeyboardShortcut BuildMenu { get => GetShortcut("BuildMenu", KeyCode.B, "Open or close the build menu."); set => Set("Keybinds", "BuildMenu", value); }
    // The unit information panel (M11-D, schema `I`): toggle the data sheet of the selected or hovered unit.
    internal static KeyboardShortcut UnitPanel { get => GetShortcut("UnitPanel", KeyCode.I, "Open the unit information panel for the selected or hovered unit."); set => Set("Keybinds", "UnitPanel", value); }


    // Commander economy (docs/02-economy.md). The payout mirrors the base game's per-player share of
    // regularIncome, which is 2.5 per 30 s in a typical mission, so IncomeMultiplier is the main tuning knob.
    internal static float IncomeIntervalSeconds { get => Get("Balance.CommanderEconomy", "IncomeIntervalSeconds", 30f); set => Set("Balance.CommanderEconomy", "IncomeIntervalSeconds", value); }
    internal static float IncomeMultiplier { get => Get("Balance.CommanderEconomy", "IncomeMultiplier", 1f); set => Set("Balance.CommanderEconomy", "IncomeMultiplier", value); }
    internal static float IncomeFallbackRegular { get => Get("Balance.CommanderEconomy", "IncomeFallbackRegular", 5f); set => Set("Balance.CommanderEconomy", "IncomeFallbackRegular", value); }
    // 350 covers any factory (120/200) with enough left for its first production cycle.
    internal static float StartingCash { get => Get("Balance.CommanderEconomy", "StartingCash", 350f); set => Set("Balance.CommanderEconomy", "StartingCash", value); }
    internal static float KillRewardMultiplier { get => Get("Balance.CommanderEconomy", "KillRewardMultiplier", 1f); set => Set("Balance.CommanderEconomy", "KillRewardMultiplier", value); }
    internal static string StartingForce { get => Get("Balance.CommanderEconomy", "StartingForce", "HLT-E,Truck2-L,6x6_1_AA,6x6_1_AT"); set => Set("Balance.CommanderEconomy", "StartingForce", value); }

    // Temporary M3 debug harness: the definition the debug key puts into the reserve.
    internal static string DebugReserveUnit { get => Get("Debug", "ReserveUnit", "6x6_1_AT"); set => Set("Debug", "ReserveUnit", value); }

    // Temporary test-build gift: `Key:Count,Key:Count` put into the Commander reserve on the first claim, so the
    // reinforce panel and naval launch can be tested without waiting for production. Set to empty to disable.
    internal static string StartingReserve { get => Get("Debug", "StartingReserve", "Corvette1:2,MBT1:2"); set => Set("Debug", "StartingReserve", value); }

    // Construction (D11). The money is the cost; build time is proportional to cost through
    // ConstructionSecondsPerCash, with a floor so a cheap emplacement still takes a moment to build.
    internal static float FactoryCostTall { get => Get("Balance.Construction", "FactoryCostTall", 120f); set => Set("Balance.Construction", "FactoryCostTall", value); }
    internal static float FactoryCostLarge { get => Get("Balance.Construction", "FactoryCostLarge", 200f); set => Set("Balance.Construction", "FactoryCostLarge", value); }
    internal static float StructureCostEmplacementMg { get => Get("Balance.Construction", "StructureCostEmplacementMG", 20f); set => Set("Balance.Construction", "StructureCostEmplacementMG", value); }
    internal static float StructureCostEmplacement23mm { get => Get("Balance.Construction", "StructureCostEmplacement23mm", 35f); set => Set("Balance.Construction", "StructureCostEmplacement23mm", value); }
    internal static float StructureCostEmplacementAtgm { get => Get("Balance.Construction", "StructureCostEmplacementATGM", 50f); set => Set("Balance.Construction", "StructureCostEmplacementATGM", value); }
    internal static float StructureCostEmplacementManpads { get => Get("Balance.Construction", "StructureCostEmplacementManpads", 40f); set => Set("Balance.Construction", "StructureCostEmplacementManpads", value); }
    internal static float StructureCostAmmoDump { get => Get("Balance.Construction", "StructureCostAmmoDump", 60f); set => Set("Balance.Construction", "StructureCostAmmoDump", value); }
    internal static float StructureCostMunitionsBunker { get => Get("Balance.Construction", "StructureCostMunitionsBunker", 90f); set => Set("Balance.Construction", "StructureCostMunitionsBunker", value); }
    internal static float StructureCostVehicleDepot { get => Get("Balance.Construction", "StructureCostVehicleDepot", 150f); set => Set("Balance.Construction", "StructureCostVehicleDepot", value); }
    internal static float ConstructionSecondsPerCash { get => Get("Balance.Construction", "ConstructionSecondsPerCash", 0.5f); set => Set("Balance.Construction", "ConstructionSecondsPerCash", value); }
    internal static float MinimumConstructionSeconds { get => Get("Balance.Construction", "MinimumConstructionSeconds", 4f); set => Set("Balance.Construction", "MinimumConstructionSeconds", value); }

    // A free builder is only sent to a site this close (M9, D28); 0 or less means no limit. A builder the player
    // assigns by hand is never distance-limited - the player chose that unit.
    internal static float BuilderAssignRangeMeters { get => Get("Balance.Construction", "BuilderAssignRangeMeters", 5000f); set => Set("Balance.Construction", "BuilderAssignRangeMeters", value); }

    // The Repairer rate that builds at the tuned ConstructionSecondsPerCash speed: a builder's own rate is read at
    // runtime and compared to this, so a faster repair vehicle builds faster (D28). 5 is the base game's Repairer
    // default, so a prefab that overrides it differs from it.
    internal static float BuilderReferenceRepairRate { get => Get("Balance.Construction", "BuilderReferenceRepairRate", 5f); set => Set("Balance.Construction", "BuilderReferenceRepairRate", value); }

    // How long an assigned builder may take to reach its site before the order releases it for another builder
    // (M11-L, O14: a builder stuck on terrain must not pin a paid order). 0 or less disables the timeout.
    internal static float BuilderTravelTimeoutSeconds { get => Get("Balance.Construction", "BuilderTravelTimeoutSeconds", 240f); set => Set("Balance.Construction", "BuilderTravelTimeoutSeconds", value); }

    // Wreckage salvage (M13, D51): a builder ordered onto a wreck recycles it for this share of the wreck's unit
    // price. 0 or less disables salvage altogether.
    internal static float WreckSalvageRefundPercent { get => Get("Balance.Caps", "WreckSalvageRefundPercent", 0.2f); set => Set("Balance.Caps", "WreckSalvageRefundPercent", value); }
    // How close a builder has to be to a wreck to recycle it (M13).
    internal static float WreckSalvageRangeMeters { get => Get("Balance.Construction", "WreckSalvageRangeMeters", 60f); set => Set("Balance.Construction", "WreckSalvageRangeMeters", value); }

    // Disband (D16): a unit driven back to a depot is recycled for this share of the price paid for it.
    internal static float DisbandRefundPercent { get => Get("Balance.Caps", "DisbandRefundPercent", 0.5f); set => Set("Balance.Caps", "DisbandRefundPercent", value); }

    // Hard caps (D12, D25). Only what the Commander paid for counts against them.
    internal static int ReserveCap { get => Get("Balance.Caps", "ReserveCap", 20); set => Set("Balance.Caps", "ReserveCap", value); }
    internal static int ActiveUnitCap { get => Get("Balance.Caps", "ActiveUnitCap", 150); set => Set("Balance.Caps", "ActiveUnitCap", value); }
    internal static int BuildingCap { get => Get("Balance.Caps", "BuildingCap", 100); set => Set("Balance.Caps", "BuildingCap", value); }

    // Production cost and time (D7, D32). Times are per category in seconds, multiplied by ProductionTimeMultiplier.
    internal static float ProductionCostMultiplier { get => Get("Balance.Production", "CostMultiplier", 1f); set => Set("Balance.Production", "CostMultiplier", value); }
    internal static float ProductionTimeMultiplier { get => Get("Balance.Production", "TimeMultiplier", 1f); set => Set("Balance.Production", "TimeMultiplier", value); }
    internal static float ProductionTimeTruck { get => Get("Balance.Production", "TimeTruckSeconds", 60f); set => Set("Balance.Production", "TimeTruckSeconds", value); }
    internal static float ProductionTimeLightVehicle { get => Get("Balance.Production", "TimeLightVehicleSeconds", 90f); set => Set("Balance.Production", "TimeLightVehicleSeconds", value); }
    internal static float ProductionTimeAfv { get => Get("Balance.Production", "TimeAfvSeconds", 120f); set => Set("Balance.Production", "TimeAfvSeconds", value); }
    internal static float ProductionTimeArtillerySam { get => Get("Balance.Production", "TimeArtillerySamSeconds", 150f); set => Set("Balance.Production", "TimeArtillerySamSeconds", value); }
    internal static float ProductionTimeMbt { get => Get("Balance.Production", "TimeMbtSeconds", 180f); set => Set("Balance.Production", "TimeMbtSeconds", value); }
    internal static float ProductionTimeShip { get => Get("Balance.Production", "TimeShipSeconds", 300f); set => Set("Balance.Production", "TimeShipSeconds", value); }





    internal static bool FogOfWarEnabled { get => Get("Balance.Information", "FogOfWarEnabled", true); set => Set("Balance.Information", "FogOfWarEnabled", value); }
    internal static float IntelDecaySeconds { get => Get("Balance.Information", "IntelDecaySeconds", 30f); set => Set("Balance.Information", "IntelDecaySeconds", value); }
    internal static float MaxFreeCameraAltitude { get => Get("Balance.Information", "MaxFreeCameraAltitude", 15000f); set => Set("Balance.Information", "MaxFreeCameraAltitude", value); }

    internal static void Initialize(ConfigFile configFile)
    {
        config = configFile;
        _ = ModEnabled;
        _ = PrimaryAction;
        _ = SecondaryAction;
        _ = AddToSelection;
        _ = CameraCenterFollow;
        _ = ToggleUi;
        _ = CameraForward;
        _ = CameraBackward;
        _ = CameraLeft;
        _ = CameraRight;
        _ = CameraRotateLeft;
        _ = CameraRotateRight;
        _ = CameraRotateDrag;
        _ = UnitPanel;
        _ = CameraForwardAlt;
        _ = CameraBackwardAlt;
        _ = CameraLeftAlt;
        _ = CameraRightAlt;
        _ = CameraFreeLook;
        _ = CoreModeOnly;
        _ = CameraBoost;
        _ = EdgeScrollEnabled;
        _ = CameraPanSpeedMultiplier;
        _ = EdgeScrollMarginPixels;
        _ = CameraZoomStep;
        _ = CameraMinAltitude;
        _ = CameraMaxAltitude;
        _ = IncomeIntervalSeconds;
        _ = IncomeMultiplier;
        _ = IncomeFallbackRegular;
        _ = StartingCash;
        _ = KillRewardMultiplier;
        _ = StartingForce;
        _ = DebugReserveUnit;
        _ = StartingReserve;
        _ = FactoryCostTall;
        _ = FactoryCostLarge;
        _ = StructureCostEmplacementMg;
        _ = StructureCostEmplacement23mm;
        _ = StructureCostEmplacementAtgm;
        _ = StructureCostEmplacementManpads;
        _ = StructureCostAmmoDump;
        _ = StructureCostMunitionsBunker;
        _ = StructureCostVehicleDepot;
        _ = ConstructionSecondsPerCash;
        _ = MinimumConstructionSeconds;
        _ = BuilderAssignRangeMeters;
        _ = BuilderReferenceRepairRate;
        _ = BuilderTravelTimeoutSeconds;
        _ = DisbandRefundPercent;
        _ = ReserveCap;
        _ = ActiveUnitCap;
        _ = BuildingCap;
        _ = ProductionCostMultiplier;
        _ = ProductionTimeMultiplier;
        _ = ProductionTimeTruck;
        _ = ProductionTimeLightVehicle;
        _ = ProductionTimeAfv;
        _ = ProductionTimeArtillerySam;
        _ = ProductionTimeMbt;
        _ = ProductionTimeShip;
        _ = FogOfWarEnabled;
        _ = IntelDecaySeconds;
        _ = MaxFreeCameraAltitude;
        MigrateBalanceDefaults(configFile);
    }

    /// <summary>Settings entries from removed features that an older config file may still contain.</summary>
    private static readonly string[,] ObsoleteEntries =
    {
        { "Air Command", "MissionMode" },
        { "Air Command", "AwacsRadiusKm" },
        { "Air Command", "CasRadiusKm" },
        { "Air Command", "AirGuardRadiusKm" },
        { "Air Command", "AradRadiusKm" },
        { "Air Command", "StrikeRadiusKm" },
        { "Air Command", "LoadoutBalance" },
        { "Air Command", "TargetAltitude" },
        { "Air Command", "IncludeInternalCannons" },
        { "Air Command", "AirGuardTargetOrdnance" },
        { "Air Command", "AradSaturationAttack" },
        { "Balance.AirCommand", "CooldownEnabled" },
        { "Balance.AirCommand", "CasCooldownSeconds" },
        { "Balance.AirCommand", "AirGuardCooldownSeconds" },
        { "Balance.AirCommand", "AradCooldownSeconds" },
        { "Balance.AirCommand", "StrikeCooldownSeconds" },
        { "Balance.AirCommand", "AwacsCooldownSeconds" },
        { "Balance.Construction", "BuilderRangeMeters" },
        { "Balance.Information", "TacticalMapFogEnabled" },
        { "Balance.Information", "CoverageOverlayRequiresActiveRadar" },
        { "Balance.SAMConstruction", "TimeScalingEnabled" },
        { "Balance.SAMConstruction", "BaseDuration" },
        { "Balance.SAMConstruction", "TerrainDifficultyMax" },
        { "Balance.SAMConstruction", "DistanceDifficultyMax" },
        { "Balance.SAMConstruction", "VulnerabilityEnabled" },
        { "Balance.Supply", "AmmoLowThresholdPercent" },
        { "Balance.Supply", "AutoResupplyEnabled" },
        { "Balance.Supply", "ResupplyCooldownSeconds" },
        { "Balance.VehicleSpawn", "Enabled" },
        { "Balance.VehicleSpawn", "CostMultiplier" },
        { "Balance.VehicleSpawn", "CostOverride" },
        { "Controls", "SwapMouseButtons" },
        { "Keybinds", "CameraDragPan" },
        { "Gameplay", "LimitToFactoryVehicles" },
        { "Gameplay", "LimitVehiclesToOwnSide" },
        { "Gameplay", "EnableMobileEmplacements" },
        { "Gameplay", "EnableAirCommand" },
        { "Keybinds", "RepeatDeployment" },
        { "Keybinds", "DeleteUnitModifier" },
        { "Keybinds", "CameraUp" },
        { "Keybinds", "CameraDown" },
        { "SAM Analyzer", "RaycastsPerFrame" },
        { "UI", "ShowCommandButton" },
        { "UI", "ShowFactionMoney" },
        { "UI", "ShowSelectionBar" },
        { "UI", "ShowPinnedUnits" },
        { "UI", "ShowUnitSystems" },
        { "UI", "ShowDepotUi" },
        { "UI", "ShowSupplyUi" },
        { "UI", "ShowAirCommandUi" },
        { "UI", "ShowSamAnalyzerUi" },
    };

    /// <summary>
    /// One-time migrations for config files created by older builds: BepInEx keeps old values when a default
    /// changes, and orphaned keys from removed features stay in the file until bound and removed once.
    /// </summary>
    private static void MigrateBalanceDefaults(ConfigFile configFile)
    {
        // Bump this when a balance default changes or obsolete entries are added. Bind with default 0: binding with
        // `currentVersion` would create the key already "migrated" and skip the migration.
        const int currentVersion = 7;
        ConfigEntry<int> version = configFile.Bind("Balance.CommanderEconomy", "BalanceVersion", 0);
        if (version.Value >= currentVersion)
        {
            return;
        }

        ConfigEntry<float> startingCash = configFile.Bind("Balance.CommanderEconomy", "StartingCash", 350f);
        if (Mathf.Abs(startingCash.Value - 100f) < 0.001f)
        {
            startingCash.Value = 350f;
        }

        // UI-4 (camera + order hotkeys): WASD pan, wheel zoom, middle drag pan, Ctrl+middle drag rotate, Alt+middle
        // free look; Q/E/R/T/F/G are order hotkeys. Old default bindings are migrated once.
        ConfigEntry<KeyboardShortcut> toggleUi = configFile.Bind("Keybinds", "ToggleUi", new KeyboardShortcut(KeyCode.U));
        if (toggleUi.Value.MainKey == KeyCode.H && toggleUi.Value.Modifiers.Count() == 0)
        {
            toggleUi.Value = new KeyboardShortcut(KeyCode.U);
        }

        ReplaceShortcut(configFile, "CameraForward", KeyCode.UpArrow, new KeyboardShortcut(KeyCode.W));
        ReplaceShortcut(configFile, "CameraBackward", KeyCode.DownArrow, new KeyboardShortcut(KeyCode.S));
        ReplaceShortcut(configFile, "CameraLeft", KeyCode.LeftArrow, new KeyboardShortcut(KeyCode.A));
        ReplaceShortcut(configFile, "CameraRight", KeyCode.RightArrow, new KeyboardShortcut(KeyCode.D));
        ReplaceShortcut(configFile, "CameraRotateLeft", KeyCode.Q, new KeyboardShortcut(KeyCode.None));
        ReplaceShortcut(configFile, "CameraRotateRight", KeyCode.E, new KeyboardShortcut(KeyCode.None));
        ReplaceShortcut(configFile, "CameraFreeLook", KeyCode.Mouse2, new KeyboardShortcut(KeyCode.Mouse2, new[] { KeyCode.LeftAlt }));

        // Bind each stale key once (moves an orphan into the bound entries) and drop it; Save then omits it.
        bool previousSaveOnSet = configFile.SaveOnConfigSet;
        configFile.SaveOnConfigSet = false;
        try
        {
            for (int i = 0; i < ObsoleteEntries.GetLength(0); i++)
            {
                string section = ObsoleteEntries[i, 0];
                string key = ObsoleteEntries[i, 1];
                configFile.Bind(section, key, string.Empty);
                configFile.Remove(new ConfigDefinition(section, key));
            }
        }
        finally
        {
            configFile.SaveOnConfigSet = previousSaveOnSet;
        }

        version.Value = currentVersion;
        configFile.Save();
    }

    private static void ReplaceShortcut(ConfigFile configFile, string key, KeyCode oldDefault, KeyboardShortcut replacement)
    {
        ConfigEntry<KeyboardShortcut> entry = configFile.Bind("Keybinds", key, replacement);
        if (entry.Value.MainKey == oldDefault && entry.Value.Modifiers.Count() == 0)
        {
            entry.Value = replacement;
        }
    }

    private static KeyboardShortcut GetShortcut(string key, KeyCode defaultKey, string description, params KeyCode[] defaultModifiers)
    {
        if (config == null) return new KeyboardShortcut(defaultKey, defaultModifiers);
        string lookup = "Keybinds/" + key;
        if (entries.TryGetValue(lookup, out ConfigEntryBase existing))
        {
            return ((ConfigEntry<KeyboardShortcut>)existing).Value;
        }

        ConfigEntry<KeyboardShortcut> created = config.Bind(
            "Keybinds",
            key,
            new KeyboardShortcut(defaultKey, defaultModifiers),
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
