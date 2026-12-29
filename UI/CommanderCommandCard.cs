using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The contextual command card (U2, M11-G): a 3x3 grid of order cells in the same screen position always, with the
/// actions that fit the current selection - ground units, a factory, a depot, or a selection with nothing to order -
/// and a fourth, contextual row of three slots below it (BUILD for a builder, RADAR ON/OFF for a radar-equipped
/// unit, and the merged DISBAND/DEL cell; REPAIR: NEAREST and RELOCATE take a free slot). Every button carries a
/// hotkey letter in a corner badge and a tooltip that says what it costs and what happens, never just the label.
/// </summary>
internal sealed class CommanderCommandCard
{
    private const float Gap = 4f;
    private const float Pad = 6f;
    private const int Columns = 3;
    private const int Rows = 3;

    /// <summary>Slots in the contextual row under the grid (M11-G, O2).</summary>
    private const int ContextSlots = 3;

    /// <summary>
    /// How long the DISBAND/DEL cell waits after the first click before it sends the disband order (M11-G revision,
    /// D41). A second click inside the window turns the pending click into a destroy instead. Without the wait the
    /// disband was issued at once and the cell flipped to CANCEL, so the second click cancelled it and a destroy
    /// could never be issued.
    /// </summary>
    private const float DestroyDecisionSeconds = 0.8f;

    private sealed class Cell
    {
        internal string Label = string.Empty;
        internal string Tip = string.Empty;
        internal string Hotkey = string.Empty;
        internal string Badge = string.Empty;
        internal System.Action? RightRun;
        internal bool Enabled = true;
        internal bool Selected;
        internal bool Danger;
        internal System.Action? Run;

        /// <summary>
        /// False when the cell only displays its key and another handler owns the press (the global build key,
        /// M12-D) - the badge is drawn, the card does not fire it.
        /// </summary>
        internal bool HotkeyFires = true;

        /// <summary>0..1 fill drawn behind the label; negative means no bar.</summary>
        internal float Progress = -1f;
    }

    private readonly CommanderSelectionService selectionService;
    private readonly CommanderMoveService moveService;
    private readonly CommanderRadarService radarService;
    private readonly CommanderRepairService repairService;
    private readonly CommanderMobileEmplacementService mobileEmplacementService;
    private readonly CommanderSpawnService spawnService;
    private readonly CommanderBuildMenu buildMenu;
    private readonly CommanderBuildService buildService;
    private readonly CommanderOrderTargetService orderTargetService;
    private readonly List<Cell> cells = new();
    private readonly List<Cell> contextCells = new();

    private string hoverTip = string.Empty;

    /// <summary>
    /// The DISBAND/DEL decision window: the unit whose first click is waiting for a possible second one, when that
    /// click happened and how many orders the unit had at that moment (so an order given meanwhile cancels it).
    /// </summary>
    private uint pendingDisbandUnitId;
    private float pendingDisbandAt;
    private int pendingDisbandOrders;

    internal CommanderCommandCard(
        CommanderSelectionService selectionService,
        CommanderMoveService moveService,
        CommanderRadarService radarService,
        CommanderRepairService repairService,
        CommanderMobileEmplacementService mobileEmplacementService,
        CommanderSpawnService spawnService,
        CommanderBuildMenu buildMenu,
        CommanderBuildService buildService,
        CommanderOrderTargetService orderTargetService)
    {
        this.selectionService = selectionService;
        this.moveService = moveService;
        this.radarService = radarService;
        this.repairService = repairService;
        this.mobileEmplacementService = mobileEmplacementService;
        this.spawnService = spawnService;
        this.buildMenu = buildMenu;
        this.buildService = buildService;
        this.orderTargetService = orderTargetService;
    }

    /// <summary>Per-frame: rebuilds the cell lists from the current selection and fires any card hotkey that was pressed.</summary>
    internal void Tick()
    {
        cells.Clear();
        contextCells.Clear();
        BuildCells();
        TickPendingDisband();

        if (RunHotkey(cells))
        {
            return;
        }

        RunHotkey(contextCells);
    }

    /// <summary>
    /// The second half of the DISBAND/DEL click (M11-G revision): once the decision window runs out with no second
    /// click, the disband drive is sent. The pending click is dropped when the unit is gone, already being removed,
    /// or was given another order in the meantime.
    /// </summary>
    private void TickPendingDisband()
    {
        if (pendingDisbandUnitId == 0u)
        {
            return;
        }

        if (Time.unscaledTime - pendingDisbandAt < DestroyDecisionSeconds)
        {
            return;
        }

        uint unitId = pendingDisbandUnitId;
        pendingDisbandUnitId = 0u;
        if (CommanderStateService.PendingRemoval(unitId, out _) != 0
            || CommanderOrderQueueService.QueuedCount(unitId) != pendingDisbandOrders
            || !new PersistentID { Id = unitId }.TryGetUnit(out Unit unit)
            || unit == null
            || unit.disabled)
        {
            return;
        }

        CommanderStateService.RequestDisband(unitId);
    }

    /// <summary>Fires the first enabled cell whose hotkey was pressed this frame; the grid is checked before the row.</summary>
    private static bool RunHotkey(List<Cell> list)
    {
        for (int i = 0; i < list.Count; i++)
        {
            Cell cell = list[i];
            if (!cell.Enabled || cell.Run == null || !cell.HotkeyFires || string.IsNullOrEmpty(cell.Hotkey))
            {
                continue;
            }

            if (Input.GetKeyDown(KeyCodeFor(cell.Hotkey)))
            {
                cell.Run.Invoke();
                return true;
            }
        }

        return false;
    }

    /// <summary>The badge letter of a configurable shortcut (M12-D): the build key is a real binding, not a literal.</summary>
    private static string HotkeyLabel(BepInEx.Configuration.KeyboardShortcut shortcut)
    {
        return shortcut.MainKey >= KeyCode.A && shortcut.MainKey <= KeyCode.Z
            ? ((char)('A' + (shortcut.MainKey - KeyCode.A))).ToString()
            : string.Empty;
    }

    private static KeyCode KeyCodeFor(string hotkey)
    {
        return hotkey.Length == 1 ? KeyCode.A + (hotkey[0] - 'A') : KeyCode.None;
    }

    internal void Draw()
    {
        Rect card = CommanderHudLayout.CommandCard;
        CommanderUiTheme.Ensure();
        GUI.Box(card, string.Empty, CommanderUiTheme.Panel);
        hoverTip = string.Empty;
        bool oldEnabled = GUI.enabled;

        // The 3x3 order grid keeps its own rect; the contextual row sits under it (M11-G).
        DrawCells(CommanderHudLayout.CommandCardGrid, cells, Rows, oldEnabled);
        DrawCells(CommanderHudLayout.CommandCardContextRow, contextCells, 1, oldEnabled);

        if (!string.IsNullOrEmpty(hoverTip))
        {
            Rect tip = new(card.x - 4f, card.y - 34f, card.width + 8f, 30f);
            GUI.Box(tip, string.Empty, CommanderUiTheme.Panel);
            GUI.Label(new Rect(tip.x + 6f, tip.y + 4f, tip.width - 12f, 22f), hoverTip, CommanderUiTheme.MutedLabel);
        }
    }

    /// <summary>Draws one block of cells (the grid or the contextual row) inside its own rect.</summary>
    private void DrawCells(Rect area, List<Cell> list, int rows, bool oldEnabled)
    {
        float cellWidth = (area.width - Pad * 2f - Gap * (Columns - 1)) / Columns;
        float cellHeight = (area.height - Pad * 2f - Gap * (rows - 1)) / rows;

        for (int i = 0; i < list.Count && i < Columns * rows; i++)
        {
            Cell cell = list[i];
            int column = i % Columns;
            int row = i / Columns;
            Rect rect = new(
                area.x + Pad + column * (cellWidth + Gap),
                area.y + Pad + row * (cellHeight + Gap),
                cellWidth,
                cellHeight);

            if (cell.Progress >= 0f)
            {
                DrawProgressFill(rect, cell.Progress);
            }

            if (cell.RightRun != null
                && Event.current.type == EventType.MouseDown
                && Event.current.button == 1
                && rect.Contains(Event.current.mousePosition))
            {
                cell.RightRun.Invoke();
                Event.current.Use();
            }

            GUI.enabled = oldEnabled && cell.Enabled;
            GUIStyle style = !cell.Enabled ? CommanderUiTheme.Button
                : cell.Danger ? CommanderUiTheme.DangerButton
                : cell.Selected ? CommanderUiTheme.SelectedButton
                : CommanderUiTheme.PrimaryButton;
            if (GUI.Button(rect, cell.Label, style) && cell.Run != null)
            {
                cell.Run.Invoke();
            }

            GUI.enabled = oldEnabled;

            // The hotkey sits in its own corner badge instead of overlapping the centred label (M11-G, O9: the
            // owner read the ATTACK cell's "Q" as "O" at 2x UI scale).
            if (!string.IsNullOrEmpty(cell.Hotkey))
            {
                Rect badge = new(rect.x + 2f, rect.y + 2f, 15f, 13f);
                GUI.Label(badge, cell.Hotkey, CommanderUiTheme.HotkeyBadge);
            }

            if (!string.IsNullOrEmpty(cell.Badge))
            {
                GUI.Label(new Rect(rect.xMax - 30f, rect.y + 1f, 26f, 16f), cell.Badge, CommanderUiTheme.Header);
            }

            if (rect.Contains(Event.current.mousePosition) && !string.IsNullOrEmpty(cell.Tip))
            {
                hoverTip = cell.Tip;
            }
        }
    }

    /// <summary>Adds one cell to the contextual row; a fourth candidate is dropped, the row holds three (M11-G).</summary>
    private void AddContext(
        string label,
        string hotkey,
        string tip,
        System.Action? run,
        bool enabled = true,
        bool selected = false,
        bool danger = false,
        float progress = -1f,
        string badge = "",
        System.Action? rightRun = null,
        bool hotkeyFires = true)
    {
        if (contextCells.Count >= ContextSlots)
        {
            return;
        }

        contextCells.Add(new Cell
        {
            Label = label,
            Hotkey = hotkey,
            Badge = badge,
            Tip = tip,
            Run = run,
            RightRun = rightRun,
            Enabled = enabled && run != null,
            Selected = selected,
            Danger = danger,
            Progress = progress,
            HotkeyFires = hotkeyFires,
        });
    }

    private void Add(
        string label,
        string hotkey,
        string tip,
        System.Action? run,
        bool enabled = true,
        bool selected = false,
        bool danger = false,
        float progress = -1f,
        string badge = "",
        System.Action? rightRun = null)
    {
        cells.Add(new Cell
        {
            Label = label,
            Hotkey = hotkey,
            Badge = badge,
            Tip = tip,
            Run = run,
            RightRun = rightRun,
            Enabled = enabled && run != null,
            Selected = selected,
            Danger = danger,
            Progress = progress,
        });
    }

    /// <summary>A filled bar behind a cell, for factory production progress (UI-2).</summary>
    private static void DrawProgressFill(Rect rect, float progress)
    {
        float fraction = Mathf.Clamp01(progress);
        if (fraction <= 0f)
        {
            return;
        }

        Color previous = GUI.color;
        GUI.color = new Color(0.24f, 0.62f, 0.52f, 0.85f);
        GUI.DrawTexture(new Rect(rect.x + 1f, rect.y + 1f, (rect.width - 2f) * fraction, rect.height - 2f), CommanderUiTheme.BorderTexture);
        GUI.color = previous;
    }

    private void BuildCells()
    {
        CommanderState? state = CommanderStateService.LocalState;
        Unit? focused = selectionService.FocusedSelection;

        // A selected pending build order gets its own card: cancel/refund or send a builder (UI-3).
        if (selectionService.HasPendingOrder && state != null)
        {
            for (int i = 0; i < state.PendingBuilds.Count; i++)
            {
                CommanderPendingBuildEntry entry = state.PendingBuilds[i];
                if (entry.OrderId == selectionService.SelectedPendingOrderId)
                {
                    BuildPendingOrderCells(entry);
                    return;
                }
            }
        }

        // A depot dispenses from the reserve and nothing else (D25).
        if (focused != null && state != null && CommanderGameAccess.GetFriendlyDepotFromUnit(focused, CommanderGameAccess.GetLocalHq()) is VehicleDepot depot && depot != null)
        {
            BuildDispenseCells(state, focused.persistentID.Id);
            return;
        }

        // A factory: held or tasked state, and the task/release switch (D7, D10, D27).
        if (focused != null && focused.GetComponent<Factory>() is Factory factory && factory != null)
        {
            BuildFactoryCells(state, focused, factory);
            return;
        }

        BuildUnitCells(focused);
    }

    private void ToggleBuildMenu()
    {
        if (!buildMenu.IsOpen)
        {
            CommanderOverlayUi.Instance?.CloseReinforceMenu();
        }

        buildMenu.Toggle();
    }

    private void BuildPendingOrderCells(CommanderPendingBuildEntry entry)
    {
        string buildingLabel = CommanderFactoryCatalog.GetBuildingLabel(entry.BuildingKey);
        bool isFactory = CommanderFactoryCatalog.IsFactoryKey(entry.BuildingKey);
        string productLabel = CommanderGameAccess.TryResolveProducibleDefinition(entry.ProductKey, out UnitDefinition definition)
            ? CommanderGameAccess.GetUnitDefinitionLabel(definition)
            : entry.ProductKey;
        string phase = entry.Progress >= 0f ? $"{entry.Progress:P0}" : "PLANNED";
        string kindName = isFactory ? "factory" : CommanderFactoryCatalog.IsSupplyKey(entry.BuildingKey) ? "supply structure" : "fortification";
        Add(
            isFactory ? $"{buildingLabel}\n{phase} {productLabel}" : $"{buildingLabel}\n{phase}",
            string.Empty,
            $"Planned {kindName}. {entry.Cost:0} cash was paid; CANCEL refunds all of it, BUILD HERE sends a CEV/jackknife.",
            null,
            enabled: false);
        Add(
            "CANCEL",
            string.Empty,
            $"Cancel this planned {buildingLabel} and refund the full {entry.Cost:0} cash.",
            () => CommanderStateService.RequestCancelBuildOrder(entry.OrderId),
            danger: true);
        uint builderId = selectionService.TryGetSelectedBuilder(out Unit builder) ? builder.persistentID.Id : 0u;
        Add(
            "BUILD HERE",
            string.Empty,
            builderId != 0u
                ? $"Send {CommanderGameAccess.GetUnitLabel(builder)} to raise this building at the marked spot."
                : "Send the closest CEV or jackknife to raise this building at the marked spot.",
            () => CommanderStateService.RequestAssignBuilderToOrder(entry.OrderId, builderId));
    }

    private void BuildDispenseCells(CommanderState state, uint depotOwnerUnitId)
    {
        for (int i = 0; i < state.Reserve.Count && cells.Count < Columns * Rows; i++)
        {
            CommanderReserveEntry entry = state.Reserve[i];
            if (entry.Count <= 0)
            {
                continue;
            }

            string key = entry.Definition;
            if (!CommanderGameAccess.TryResolveVehicleDefinition(key, out VehicleDefinition definition))
            {
                // Ships are launched from the naval panel, not dispensed at a land depot (M7).
                continue;
            }

            string label = CommanderGameAccess.GetVehicleLabel(definition);
            int queued = 0;
            for (int q = 0; q < state.DispenseQueues.Count; q++)
            {
                CommanderDispenseQueueEntry queueEntry = state.DispenseQueues[q];
                if (queueEntry.DepotOwnerUnitId == depotOwnerUnitId
                    && string.Equals(queueEntry.Definition, key, System.StringComparison.Ordinal))
                {
                    queued = queueEntry.Count;
                    break;
                }
            }

            // Just the unit name: the button is on a depot, so dispensing is the only thing it can mean.
            Add(
                $"{label}  x{entry.Count}",
                string.Empty,
                queued > 0
                    ? $"Spawn one {label} at this depot from the reserve. {queued} queued; right-click the card to clear the queue."
                    : $"Spawn one {label} at this depot from the reserve. No cash - it was paid when it was produced.",
                () => CommanderStateService.RequestDispense(key, depotOwnerUnitId),
                badge: queued > 0 ? queued.ToString() : string.Empty,
                rightRun: queued > 0 ? () => CommanderStateService.RequestClearDispenseQueue(key, depotOwnerUnitId) : null);
        }

        if (cells.Count == 0)
        {
            Add("RESERVE EMPTY", string.Empty, "Nothing is waiting in the reserve. Produce units at a factory.", null, enabled: false);
        }

        if (cells.Count < Columns * Rows)
        {
            bool hasRally = spawnService.TryGetSelectedRallyPoint(out _);
            Add(
                hasRally ? "CLEAR RALLY" : "SET RALLY",
                "G",
                "Units dispensed here drive to this depot's rally point when one is set.",
                hasRally ? spawnService.ClearRallyPoint : spawnService.BeginRallyPointSelection,
                selected: hasRally);
        }
    }

    private void BuildFactoryCells(CommanderState? state, Unit factoryUnit, Factory factory)
    {
        FactionHQ? hq = CommanderGameAccess.GetLocalHq();
        uint factoryId = factoryUnit.persistentID.Id;
        string productKey = string.Empty;
        bool paused = false;
        bool tasked = false;
        bool controlled = state != null
            && CommanderProductionService.TryGetOrder(hq, factoryId, out productKey, out paused, out tasked);

        if (controlled)
        {
            string label = CommanderGameAccess.TryResolveProducibleDefinition(productKey, out UnitDefinition definition)
                ? CommanderGameAccess.GetUnitDefinitionLabel(definition)
                : productKey;
            float progress = 0f;
            byte pauseReason = CommanderFactoryPauseReason.None;
            for (int i = 0; i < state!.Factories.Count; i++)
            {
                if (state.Factories[i].FactoryId == factoryId)
                {
                    progress = state.Factories[i].Progress;
                    pauseReason = state.Factories[i].PauseReason;
                    break;
                }
            }

            string reason = CommanderFactoryPauseReason.Describe(pauseReason);
            string stateText = paused ? reason : progress.ToString("P0");
            Add($"{label}\n{stateText}", string.Empty, tasked
                    ? $"Tasked mission factory: its output goes to your reserve and you pay for it (D27)."
                    : $"This factory builds {label} and nothing else. It pauses when you cannot pay or the reserve is full.",
                null,
                enabled: false,
                selected: pauseReason == CommanderFactoryPauseReason.Manual,
                progress: progress);

            if (!tasked)
            {
                Add(
                    paused ? "RESUME" : "PAUSE",
                    "P",
                    paused ? "Let this factory produce again." : "Hold this factory without releasing it.",
                    () => CommanderStateService.RequestPauseFactory(factoryId, !paused),
                    selected: paused);
            }
            else
            {
                Add(
                    "RELEASE",
                    "T",
                    "Hand this factory back to the faction's own supply; it stops feeding your reserve.",
                    () => CommanderStateService.RequestReleaseFactory(factoryId),
                    danger: true);
            }

            return;
        }

        bool taskable = factory.factoryType == Factory.FactoryType.Vehicles && factory.productionUnit is VehicleDefinition;
        Add(
            taskable ? "TASK FACTORY" : "CANNOT TASK",
            "T",
            taskable
                ? "Take this mission factory over: it produces for your reserve and you pay full price; the faction gets nothing from it while tasked."
                : "Only a factory that builds ground vehicles can be tasked (D17).",
            taskable ? () => CommanderStateService.RequestTaskFactory(factoryId) : null,
            enabled: taskable);
    }

    /// <summary>True when at least one selected unit is a commandable ground vehicle (the ground console orders).</summary>
    private bool HasCommandableGroundUnit()
    {
        IReadOnlyList<Unit> selected = selectionService.SelectedUnits;
        for (int i = 0; i < selected.Count; i++)
        {
            if (selected[i] is GroundVehicle && CommanderGameAccess.ShouldAllowCommanderMove(selected[i]))
            {
                return true;
            }
        }

        return false;
    }

    private void BuildUnitCells(Unit? focused)
    {
        bool hasCommandable = moveService.HasCommandableSelection;
        // Wargame console hotkeys (D40, U15, D41): STOP E, ATTACK Q, FIRE POS T, MOVE FAST F, FAST ATTACK R (the
        // owner's addition) and REVERSE G. HOLD and AI stay mouse-only; the earlier UI-4 bindings are unbound
        // rather than doubled. Contextual cells live in the row below the grid (M11-G).
        Add(
            "STOP",
            "E",
            "Cancel all current and queued orders and stop in place (E).",
            moveService.StopSelectedUnits,
            enabled: hasCommandable);

        // Console orders (M11-B, D40/U15): ATTACK Q, FIRE POS T, MOVE FAST F. Each one asks for a target point at the
        // cursor (FIRE POS a fixed-size area), the point is set with a right click (M12-A, D50) and Shift+send queues
        // it behind the current orders. Pressing the same cell (or hotkey) again takes the pick back.
        bool hasGround = hasCommandable && HasCommandableGroundUnit();
        Add(
            "ATTACK",
            "Q",
            "Attack-move: advance to the point, stop and engage anything spotted on the way, resume when clear, hold position on arrival (Q). Right-click the target; Shift queues it behind the current orders.",
            () => orderTargetService.Toggle(CommanderOrderKind.Attack),
            enabled: hasGround,
            selected: orderTargetService.PendingKind == CommanderOrderKind.Attack);
        Add(
            "FIRE POS",
            "T",
            "Designate a fixed 80 m area: the unit moves into the circle, holds and engages there (T). Right-click the target; Shift queues it behind the current orders.",
            () => orderTargetService.Toggle(CommanderOrderKind.FirePos),
            enabled: hasGround,
            selected: orderTargetService.PendingKind == CommanderOrderKind.FirePos);
        Add(
            "MOVE FAST",
            "F",
            "Fast road move to the point: travel by the base game's road network instead of across country (F). Right-click the target; Shift queues it behind the current orders.",
            () => orderTargetService.Toggle(CommanderOrderKind.MoveFast),
            enabled: hasGround,
            selected: orderTargetService.PendingKind == CommanderOrderKind.MoveFast);
        Add(
            "FAST ATTACK",
            "R",
            "Fast attack-move: travel by the road network like MOVE FAST, and stop and engage anything spotted on the way, resuming when clear (R). Right-click the target; Shift queues it behind the current orders.",
            () => orderTargetService.Toggle(CommanderOrderKind.FastAttack),
            enabled: hasGround,
            selected: orderTargetService.PendingKind == CommanderOrderKind.FastAttack);
        Add(
            "REVERSE",
            "G",
            "Back toward the point keeping the hull forward (G): the unit backs up at reverse speed and only turns its tail toward the point, so it never has to swing round. Right-click the target; Shift queues it behind the current orders.",
            () => orderTargetService.Toggle(CommanderOrderKind.Reverse),
            enabled: hasGround,
            selected: orderTargetService.PendingKind == CommanderOrderKind.Reverse);

        Add(
            "HOLD",
            string.Empty,
            "Hold position: stay in place and engage only what comes into range.",
            moveService.HoldSelectedUnits,
            enabled: hasCommandable,
            selected: focused != null && focused is GroundVehicle vehicle && vehicle.NetworkholdPosition);
        Add(
            "AI",
            string.Empty,
            "Hand the selection back to the base game's own AI (drops their queued orders).",
            moveService.ResumeAiForSelectedUnits,
            enabled: hasCommandable);

        AddHaulerCell(focused);

        // There is no ROAD cell any more (O1, D41): the transport mode is implicit in the order - a plain move
        // drives across country, MOVE FAST travels by the road network - so there is nothing to toggle by hand.

        // The contextual row below the grid (M11-G, O2, D41): three slots, filled in the owner's order - BUILD for a
        // builder, RADAR ON/OFF for a radar-equipped unit, the merged DISBAND/DEL cell - and REPAIR: NEAREST /
        // RELOCATE take a free slot when the selection offers them. Pinning is gone; the grid keeps the orders only.
        bool canBuild = CommanderConstructionService.IsBuilder(focused);
        if (canBuild || buildMenu.IsOpen)
        {
            // The key is a global binding owned by the overlay tick (M12-D, O38): the cell only shows the badge, so
            // one press never toggles twice.
            AddContext(
                buildMenu.IsOpen ? "BUILD  <" : "BUILD",
                canBuild ? HotkeyLabel(CommanderSettings.BuildMenu) : string.Empty,
                canBuild
                    ? "Build a factory, a fortification or a supply structure. Pick the building (and a product for a factory), place it, and a CEV or jackknife drives there and constructs it."
                    : "Select a CEV or jackknife to build.",
                ToggleBuildMenu,
                enabled: canBuild,
                selected: buildMenu.IsOpen,
                hotkeyFires: false);
        }

        if (focused != null && radarService.TryGetFocusedState(out CommanderRadarService.RadarState radarState) && radarState.HasRadar)
        {
            AddContext(
                radarState.IsRadarOnline ? "RADAR OFF" : "RADAR ON",
                "C",
                "Switch this unit's own radar emitter.",
                radarService.ToggleRadar,
                selected: radarState.IsRadarOnline);
        }

        AddDisbandCell(focused);

        if (focused != null && repairService.IsRepairUnit(focused))
        {
            // Three states now (owner report): the cell cycles priority -> nearest -> off, so a builder can be told
            // to only build and follow orders instead of driving off to repair a damaged structure.
            CommanderRepairMode repairMode = repairService.GetMode(focused);
            AddContext(
                repairMode switch
                {
                    CommanderRepairMode.Nearest => "REPAIR: NEAREST",
                    CommanderRepairMode.Off => "REPAIR: OFF",
                    _ => "REPAIR: PRIORITY",
                },
                string.Empty,
                "Cycles the repairer: priority uses the base game's weighting, nearest targets the closest damaged "
                + "friendly structure, off keeps this unit on its own orders - so a builder only builds.",
                () => repairService.CycleMode(focused),
                selected: repairMode != CommanderRepairMode.Priority);
        }

        if (focused != null && CommanderResupplyService.IsLogisticsUnit(focused))
        {
            // Ground logistics resupply switch (M8, D8): a faction-wide three-state policy like the repair cell, shown
            // on any unit that carries a base-game Rearmer (ammo truck, ammo dump, munitions bunker).
            CommanderResupplyMode resupplyMode = CommanderResupplyService.Mode;
            AddContext(
                resupplyMode switch
                {
                    CommanderResupplyMode.CommanderUnits => "RESUPPLY: COMMANDER",
                    CommanderResupplyMode.Off => "RESUPPLY: OFF",
                    _ => "RESUPPLY: ALL",
                },
                string.Empty,
                "Cycles automatic ammunition resupply (ammo-truck dispatch): all units (base game), only the Commander's "
                + "units, or off (manual only - drive an ammo truck next to a unit or park it by an ammo depot, bunker "
                + "or truck).",
                CommanderResupplyService.CycleMode,
                selected: resupplyMode != CommanderResupplyMode.AllUnits);
        }

        if (focused != null && mobileEmplacementService.IsMoveablePayload(focused))
        {
            bool relocating = mobileEmplacementService.IsRelocating(focused);
            bool hauler = mobileEmplacementService.HasAvailableHauler(focused);
            CommanderUnitClass payloadClass = CommanderMobileEmplacementService.PayloadClass(focused);
            AddContext(
                relocating ? "RELOCATING" : "RELOCATE",
                string.Empty,
                $"Bring in the nearest idle HLT/MSV {CommanderUnitClassCatalog.HaulerFamilyName(payloadClass)} to move "
                + $"this {(payloadClass == CommanderUnitClass.Container ? "container" : "trailer")} where you click.",
                mobileEmplacementService.BeginRelocation,
                enabled: !relocating && hauler);
        }

    }

    /// <summary>
    /// The ninth order-grid cell for a selected hauler (M17, O51): LOAD picks a trailer/container target, UNLOAD
    /// picks the terrain drop point, and the cell shows the 10 s handling progress while loading or unloading.
    /// Both are queueable console orders (Shift+right click) exactly like ATTACK or MOVE FAST.
    /// </summary>
    private void AddHaulerCell(Unit? focused)
    {
        if (focused == null || !CommanderMobileEmplacementService.IsHaulerUnit(focused))
        {
            return;
        }

        uint unitId = focused.persistentID.Id;
        CommanderState? state = CommanderStateService.LocalState;
        if (state != null && state.TryGetCarryForHauler(unitId, out CommanderCarryEntry carry))
        {
            if (carry.Stage == (byte)CommanderCarryStage.Approaching)
            {
                Add(
                    "TO LOAD",
                    string.Empty,
                    $"Fast-moving to the {carry.PayloadName}. The 10 s load starts when the hauler arrives.",
                    null,
                    enabled: false);
                return;
            }

            if (carry.Stage == (byte)CommanderCarryStage.Loading)
            {
                float progress = Mathf.Clamp01(carry.Progress);
                Add(
                    $"LOADING {progress:P0}",
                    string.Empty,
                    $"Loading the {carry.PayloadName} (10 seconds). The order continues when it is attached.",
                    null,
                    enabled: false,
                    progress: progress);
                return;
            }

            if (carry.Stage == (byte)CommanderCarryStage.Unloading)
            {
                float progress = Mathf.Clamp01(carry.Progress);
                Add(
                    $"UNLOADING {progress:P0}",
                    string.Empty,
                    $"Setting the {carry.PayloadName} down (10 seconds).",
                    null,
                    enabled: false,
                    progress: progress);
                return;
            }

            if (carry.Stage == (byte)CommanderCarryStage.Carried)
            {
                Add(
                    "UNLOAD",
                    "L",
                    $"Set the {carry.PayloadName} down where you right-click on the terrain (10 seconds). Shift queues it behind the current orders; the hauler stops clear of the spot.",
                    () => orderTargetService.Toggle(CommanderOrderKind.Unload),
                    selected: orderTargetService.PendingKind == CommanderOrderKind.Unload);
                return;
            }
        }

        CommanderUnitClass payloadClass = CommanderMobileEmplacementService.HaulerPayloadClass(focused);
        string payloadLabel = payloadClass == CommanderUnitClass.Container ? "container" : "trailer";
        Add(
            "LOAD",
            "L",
            $"Load a {payloadLabel}: left-click this cell then right-click the target (or simply right-click the target with this hauler selected). Out of reach it fast-moves there by road; Shift queues it behind the current orders.",
            () => orderTargetService.Toggle(CommanderOrderKind.Load),
            selected: orderTargetService.PendingKind == CommanderOrderKind.Load);
    }

    /// <summary>
    /// The merged DISBAND/DEL cell (M11-G, D41; replaces the separate DEL and DISBAND cells): one click sends the
    /// unit back to the nearest depot to be recycled for half its price, a fast second click destroys it outright
    /// after the server's 5 s grace period. The single click waits <see cref="DestroyDecisionSeconds"/> before it
    /// sends the disband, so the second click can still turn it into a destroy (owner report after M11-G: the cell
    /// flipped to CANCEL at once, so a destroy could never be issued). While either is running - the drive to the
    /// depot or the destroy grace - the cell reads `CANCEL` and a click cancels that, and any other order given to
    /// the unit cancels it too.
    /// </summary>
    private void AddDisbandCell(Unit? focused)
    {
        bool owned = focused != null && CommanderOwnershipService.TryGetOwner(focused.persistentID.Id, out _);
        // Ground vehicles drive back to a depot, ships sail back to the faction's sea spawn point (M7 remainder).
        bool mobile = focused is GroundVehicle || focused is Ship;
        bool canAct = owned && mobile && focused != null;
        if (!canAct)
        {
            // No dead placeholder cell (M12-D, O39): the contextual row holds three cells, and a permanently disabled
            // DISBAND cell took the slot REPAIR or RESUPPLY needed on a unit that cannot be disbanded at all.
            return;
        }

        uint unitId = focused!.persistentID.Id;

        byte removalKind = canAct ? CommanderStateService.PendingRemoval(unitId, out _) : (byte)0;
        bool disbanding = removalKind == CommanderPendingRemovalKind.Disband;
        bool pendingDestroy = removalKind == CommanderPendingRemovalKind.Destroy;
        bool cancelling = disbanding || pendingDestroy;
        bool waiting = canAct && !cancelling && pendingDisbandUnitId == unitId;

        string label = cancelling ? "CANCEL" : "DISBAND / 2x DEL";
        bool ship = focused is Ship;
        string tip = pendingDestroy
            ? "This unit is about to be destroyed. Click CANCEL, or give it any other order, to stop it."
            : disbanding
                ? (ship
                    ? "This ship is sailing back to the sea spawn point to be recycled. Click CANCEL, or give it any other order, to stop it."
                    : "This unit is driving to a depot to be recycled. Click CANCEL, or give it any other order, to stop it.")
                : waiting
                    ? "Click again now to destroy this unit instead (5 s grace period), or wait a moment and it disbands."
                    : (ship
                        ? "Click once: send this ship back to the sea spawn point to be recycled for half its price. Double click: destroy it outright after a 5 s grace period - another order or another click cancels."
                        : "Click once: send this unit back to the nearest depot to be recycled for half its price. Double click: destroy it outright after a 5 s grace period - another order or another click cancels.");

        AddContext(
            label,
            string.Empty,
            tip,
            () => OnDisbandCellClicked(unitId),
            enabled: true,
            selected: cancelling || waiting,
            danger: !cancelling);
    }

    /// <summary>
    /// The DISBAND/DEL click state machine (M11-G revision, D41): a running disband drive or destroy grace is
    /// cancelled; a second click inside <see cref="DestroyDecisionSeconds"/> destroys; the first click just starts
    /// the decision window, and <see cref="TickPendingDisband"/> sends the disband when it runs out.
    /// </summary>
    private void OnDisbandCellClicked(uint unitId)
    {
        byte removalKind = CommanderStateService.PendingRemoval(unitId, out _);
        if (removalKind == CommanderPendingRemovalKind.Destroy)
        {
            pendingDisbandUnitId = 0u;
            CommanderStateService.RequestCancelDestroy(unitId);
            return;
        }

        if (removalKind == CommanderPendingRemovalKind.Disband)
        {
            pendingDisbandUnitId = 0u;
            CommanderStateService.RequestCancelDisband(unitId);
            return;
        }

        float now = Time.unscaledTime;
        if (pendingDisbandUnitId == unitId && now - pendingDisbandAt <= DestroyDecisionSeconds)
        {
            pendingDisbandUnitId = 0u;
            CommanderStateService.RequestDestroy(unitId);
            return;
        }

        pendingDisbandUnitId = unitId;
        pendingDisbandAt = now;
        pendingDisbandOrders = CommanderOrderQueueService.QueuedCount(unitId);
    }
}
