using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The contextual 3x3 command grid (U2): the same nine cells in the same screen position always, with the actions
/// that fit the current selection - ground units, a factory, a depot, or a selection with nothing to order. Every
/// button carries a hotkey letter and a tooltip that says what it costs and what happens, never just the label.
/// </summary>
internal sealed class CommanderCommandCard
{
    private const float Gap = 4f;
    private const float Pad = 6f;
    private const int Columns = 3;
    private const int Rows = 3;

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

        /// <summary>0..1 fill drawn behind the label; negative means no bar.</summary>
        internal float Progress = -1f;
    }

    private readonly CommanderSelectionService selectionService;
    private readonly CommanderMoveService moveService;
    private readonly CommanderDirectPathService directPathService;
    private readonly CommanderRadarService radarService;
    private readonly CommanderRepairService repairService;
    private readonly CommanderMobileEmplacementService mobileEmplacementService;
    private readonly CommanderSpawnService spawnService;
    private readonly CommanderBuildMenu buildMenu;
    private readonly CommanderBuildService buildService;
    private readonly CommanderOrderTargetService orderTargetService;
    private readonly List<Cell> cells = new();

    private string hoverTip = string.Empty;

    internal CommanderCommandCard(
        CommanderSelectionService selectionService,
        CommanderMoveService moveService,
        CommanderDirectPathService directPathService,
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
        this.directPathService = directPathService;
        this.radarService = radarService;
        this.repairService = repairService;
        this.mobileEmplacementService = mobileEmplacementService;
        this.spawnService = spawnService;
        this.buildMenu = buildMenu;
        this.buildService = buildService;
        this.orderTargetService = orderTargetService;
    }

    /// <summary>Per-frame: rebuilds the cell list from the current selection and fires any card hotkey that was pressed.</summary>
    internal void Tick()
    {
        cells.Clear();
        BuildCells();

        for (int i = 0; i < cells.Count; i++)
        {
            Cell cell = cells[i];
            if (!cell.Enabled || cell.Run == null || string.IsNullOrEmpty(cell.Hotkey))
            {
                continue;
            }

            if (Input.GetKeyDown(KeyCodeFor(cell.Hotkey)))
            {
                cell.Run.Invoke();
                return;
            }
        }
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

        float cellWidth = (card.width - Pad * 2f - Gap * (Columns - 1)) / Columns;
        float cellHeight = (card.height - Pad * 2f - Gap * (Rows - 1)) / Rows;
        bool oldEnabled = GUI.enabled;

        for (int i = 0; i < cells.Count && i < Columns * Rows; i++)
        {
            Cell cell = cells[i];
            int column = i % Columns;
            int row = i / Columns;
            Rect rect = new(
                card.x + Pad + column * (cellWidth + Gap),
                card.y + Pad + row * (cellHeight + Gap),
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
            if (!string.IsNullOrEmpty(cell.Hotkey))
            {
                GUI.Label(new Rect(rect.x + 3f, rect.y + 1f, rect.width - 6f, 14f), cell.Hotkey, CommanderUiTheme.MutedLabel);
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

        if (!string.IsNullOrEmpty(hoverTip))
        {
            Rect tip = new(card.x - 4f, card.y - 34f, card.width + 8f, 30f);
            GUI.Box(tip, string.Empty, CommanderUiTheme.Panel);
            GUI.Label(new Rect(tip.x + 6f, tip.y + 4f, tip.width - 12f, 22f), hoverTip, CommanderUiTheme.MutedLabel);
        }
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
        Add(
            isFactory ? $"{buildingLabel}\n{phase} {productLabel}" : $"{buildingLabel}\n{phase}",
            string.Empty,
            $"{(isFactory ? "Planned factory." : "Planned fortification.")} {entry.Cost:0} cash was paid; CANCEL refunds all of it, BUILD HERE sends a CEV/jackknife.",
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
        // Wargame console hotkeys (D40, U15). STOP is E and clears the whole order queue; ATTACK, FIRE POS,
        // MOVE FAST and REVERSE take Q, T, F and G in M11-B, so HOLD and AI are mouse-only until then and the
        // earlier UI-4 bindings are unbound rather than doubled. Contextual cells (TASK on a factory, RALLY on a
        // depot, RADAR, BUILD) keep their own keys because they are not unit-selection commands.
        Add(
            "STOP",
            "E",
            "Cancel all current and queued orders and stop in place (E).",
            moveService.StopSelectedUnits,
            enabled: hasCommandable);

        // Console orders (M11-B, D40/U15): ATTACK Q, FIRE POS T, MOVE FAST F. Each one asks for a target point at the
        // cursor (FIRE POS also an area radius on the wheel) and Shift+send queues it behind the current orders.
        bool hasGround = hasCommandable && HasCommandableGroundUnit();
        Add(
            "ATTACK",
            "Q",
            "Attack-move: advance to the point and engage anything spotted on the way; hold position on arrival (Q). Shift sends it as the next queued order.",
            () => orderTargetService.Begin(CommanderOrderKind.Attack),
            enabled: hasGround,
            selected: orderTargetService.PendingKind == CommanderOrderKind.Attack);
        Add(
            "FIRE POS",
            "T",
            "Designate an area: the unit moves into the circle, holds and engages there. The mouse wheel sizes the circle (T).",
            () => orderTargetService.Begin(CommanderOrderKind.FirePos),
            enabled: hasGround,
            selected: orderTargetService.PendingKind == CommanderOrderKind.FirePos);
        Add(
            "MOVE FAST",
            "F",
            "Fast road move to the point: travel by the road network, restoring the unit's own road setting afterwards (F).",
            () => orderTargetService.Begin(CommanderOrderKind.MoveFast),
            enabled: hasGround,
            selected: orderTargetService.PendingKind == CommanderOrderKind.MoveFast);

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

        bool canRoad = focused != null
            && directPathService.CanConfigure(focused)
            && !CommanderMobileEmplacementService.IsReservedHauler(focused);
        bool roadBlocked = canRoad && directPathService.IsEnabled(focused);
        // No hotkey: keeping a unit off the roads is a state toggle, not an action command.
        Add(
            roadBlocked ? "ROAD OFF" : "ROAD ON",
            string.Empty,
            canRoad
                ? "Let this unit use the base game's road network, or drive straight across country."
                : "Select one friendly ground vehicle to change its road setting.",
            directPathService.ToggleFocusedUnit,
            enabled: canRoad,
            selected: roadBlocked);

        // Pinning is gone: control groups (Ctrl+0-9) do the job and the group card shows them. Delete stays.
        Add(
            "DEL",
            string.Empty,
            "Delete the selected units.",
            selectionService.DeleteSelectedUnits,
            enabled: selectionService.CanDeleteSelection,
            danger: true);

        bool owned = focused != null && CommanderOwnershipService.TryGetOwner(focused.persistentID.Id, out _);
        Add(
            "DISBAND",
            string.Empty,
            owned
                ? "Send this unit back to the nearest depot; it is recycled there for half the price paid."
                : "Only a unit the Commander produced can be disbanded.",
            focused != null && owned ? () => CommanderStateService.RequestDisband(focused.persistentID.Id) : null,
            enabled: focused != null && owned && focused is GroundVehicle,
            danger: true);

        if (focused != null && radarService.TryGetFocusedState(out CommanderRadarService.RadarState radarState) && radarState.HasRadar)
        {
            Add(
                radarState.IsRadarOnline ? "RADAR OFF" : "RADAR ON",
                "C",
                "Switch this unit's own radar emitter.",
                radarService.ToggleRadar,
                selected: radarState.IsRadarOnline);
        }

        if (focused != null && repairService.IsRepairUnit(focused))
        {
            bool nearest = repairService.UsesNearestTarget(focused);
            Add(
                nearest ? "REPAIR: NEAREST" : "REPAIR: PRIORITY",
                string.Empty,
                "Nearest repair targets the closest damaged friendly structure; priority uses the base game's weighting.",
                () => repairService.ToggleNearestTarget(focused),
                selected: nearest);
        }

        // Building is only the builder's job (owner): the BUILD command exists while a CEV or jackknife is selected.
        bool canBuild = CommanderConstructionService.IsBuilder(focused);
        if (canBuild || buildMenu.IsOpen)
        {
            Add(
                buildMenu.IsOpen ? "BUILD  <" : "BUILD  [B]",
                canBuild ? "B" : string.Empty,
                canBuild
                    ? "Build a factory or an emplacement (key B). Pick the building (and a product for a factory), place it, and a CEV or jackknife drives there and constructs it."
                    : "Select a CEV or jackknife to build.",
                ToggleBuildMenu,
                enabled: canBuild,
                selected: buildMenu.IsOpen);
        }

        if (focused != null && mobileEmplacementService.IsMoveableTrailer(focused))
        {
            bool relocating = mobileEmplacementService.IsRelocating(focused);
            bool hauler = mobileEmplacementService.HasAvailableHauler(focused);
            Add(
                relocating ? "RELOCATING" : "RELOCATE",
                string.Empty,
                "Move this trailer with an idle tractor or flatbed within 300 m.",
                mobileEmplacementService.BeginRelocation,
                enabled: !relocating && hauler);
        }
    }
}
