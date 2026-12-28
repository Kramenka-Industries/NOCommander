using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Depot selection and rally-point plumbing for the Commander HUD. The depot shop and its staged spawn list are
/// gone: a depot only dispenses from the Commander reserve through <see cref="CommanderDepotService"/>, and quick
/// reinforce reuses that same pipeline. What remains here is which friendly depot is selected, its rally point
/// (for the RALLY marker and the SET/CLEAR RALLY cell), and the tactical-map click that picks a rally point.
/// </summary>
internal sealed class CommanderSpawnService
{
    private const float DepotRefreshIntervalSeconds = 5f;

    private sealed class DepotRallyState
    {
        internal bool HasRallyPoint;
        internal GlobalPosition RallyPoint;
    }

    private sealed class VehicleDepotEntry
    {
        internal VehicleDepotEntry(VehicleDepot depot, Unit owner)
        {
            Depot = depot;
            Owner = owner;
        }

        internal VehicleDepot Depot { get; }
        internal Unit Owner { get; }
    }

    private readonly CommanderSelectionService selectionService;
    private readonly CommanderTacticalMapService tacticalMapService;
    private readonly CommanderMapClickTracker rallyClickTracker = new();
    private readonly List<VehicleDepotEntry> depots = new();
    private readonly Dictionary<VehicleDepot, DepotRallyState> rallyStates = new();

    private bool awaitingRallyPointSelection;
    private VehicleDepot? rallySelectionDepot;
    private float nextDepotRefreshTime;

    internal static CommanderSpawnService? Instance { get; private set; }

    internal CommanderSpawnService(
        CommanderSelectionService selectionService,
        CommanderTacticalMapService tacticalMapService)
    {
        this.selectionService = selectionService;
        this.tacticalMapService = tacticalMapService;
        Instance = this;
    }

    internal VehicleDepot? SelectedDepot { get; private set; }
    internal bool AwaitingRallyPointSelection => awaitingRallyPointSelection;

    internal void Activate()
    {
        awaitingRallyPointSelection = false;
        rallySelectionDepot = null;
        SelectedDepot = null;
        nextDepotRefreshTime = CommanderScheduler.Stagger("spawn.depots", DepotRefreshIntervalSeconds, 0.8f);
        RefreshDepots();
        SyncSelectedDepotFromSelection();
    }

    internal void Deactivate()
    {
        awaitingRallyPointSelection = false;
        rallySelectionDepot = null;
        SelectedDepot = null;
        depots.Clear();
        rallyClickTracker.Reset();
    }

    internal void ResetSession()
    {
        Deactivate();
        rallyStates.Clear();
    }

    internal void TickActive()
    {
        if (CommanderScheduler.IsDue(ref nextDepotRefreshTime, DepotRefreshIntervalSeconds))
        {
            RefreshDepots();
        }

        SyncSelectedDepotFromSelection();
        UpdateRallySelectionState();
        HandleRallyPointMapSelection();
    }

    internal bool IsMapInteractionActive()
    {
        return DynamicMap.mapMaximized && !tacticalMapService.IsOpen;
    }

    internal bool TryGetSelectedRallyPoint(out GlobalPosition rallyPoint)
    {
        if (SelectedDepot != null
            && rallyStates.TryGetValue(SelectedDepot, out DepotRallyState state)
            && state.HasRallyPoint)
        {
            rallyPoint = state.RallyPoint;
            return true;
        }

        rallyPoint = default;
        return false;
    }

    internal void BeginRallyPointSelection()
    {
        if (SelectedDepot == null || !tacticalMapService.Open())
        {
            return;
        }

        awaitingRallyPointSelection = true;
        rallySelectionDepot = SelectedDepot;
        tacticalMapService.SuppressMapFollow = true;
        rallyClickTracker.Reset();
    }

    internal void ClearRallyPoint()
    {
        if (SelectedDepot == null || !rallyStates.TryGetValue(SelectedDepot, out DepotRallyState state))
        {
            return;
        }

        state.HasRallyPoint = false;
    }

    internal bool TrySetRallyPointFromWorld(Vector2 screenPosition)
    {
        if (!awaitingRallyPointSelection || rallySelectionDepot == null)
        {
            return false;
        }

        if (CommanderGameAccess.TryRaycastWorldPosition(screenPosition, out GlobalPosition rallyPoint))
        {
            CompleteRallyPointSelection(rallyPoint);
        }

        return true;
    }

    private void CompleteRallyPointSelection(GlobalPosition rallyPoint)
    {
        if (rallySelectionDepot == null)
        {
            return;
        }

        DepotRallyState state = GetOrCreateRallyState(rallySelectionDepot);
        state.HasRallyPoint = true;
        state.RallyPoint = rallyPoint;
        awaitingRallyPointSelection = false;
        rallySelectionDepot = null;
        tacticalMapService.SuppressMapFollow = false;
        rallyClickTracker.Reset();
    }

    private void RefreshDepots()
    {
        depots.Clear();
        VehicleDepot[] sceneDepots = Object.FindObjectsByType<VehicleDepot>(FindObjectsSortMode.None);
        FactionHQ? localHq = CommanderGameAccess.GetLocalHq();
        for (int i = 0; i < sceneDepots.Length; i++)
        {
            VehicleDepot depot = sceneDepots[i];
            Unit? owner = CommanderGameAccess.GetDepotOwner(depot);
            if (owner == null || !CommanderGameAccess.IsFriendlyUnit(owner, localHq))
            {
                continue;
            }

            depots.Add(new VehicleDepotEntry(depot, owner));
        }
    }

    private void SyncSelectedDepotFromSelection()
    {
        Unit? focusedUnit = selectionService.FocusedSelection;
        VehicleDepot? resolvedDepot = null;

        if (focusedUnit != null)
        {
            for (int i = 0; i < depots.Count; i++)
            {
                VehicleDepotEntry entry = depots[i];
                if (ReferenceEquals(entry.Owner, focusedUnit))
                {
                    resolvedDepot = entry.Depot;
                    break;
                }
            }

            resolvedDepot ??= CommanderGameAccess.GetFriendlyDepotFromUnit(focusedUnit, CommanderGameAccess.GetLocalHq());
        }

        if (!ReferenceEquals(SelectedDepot, resolvedDepot))
        {
            SelectedDepot = resolvedDepot;
            if (SelectedDepot != null)
            {
                GetOrCreateRallyState(SelectedDepot);
            }
        }
    }

    private void UpdateRallySelectionState()
    {
        if (!awaitingRallyPointSelection)
        {
            return;
        }

        if (!DynamicMap.mapMaximized)
        {
            awaitingRallyPointSelection = false;
            rallySelectionDepot = null;
            tacticalMapService.SuppressMapFollow = false;
            rallyClickTracker.Reset();
        }
    }

    private void HandleRallyPointMapSelection()
    {
        if (!awaitingRallyPointSelection || !DynamicMap.mapMaximized)
        {
            return;
        }

        DynamicMap? dynamicMap = SceneSingleton<DynamicMap>.i;
        if (dynamicMap == null || rallySelectionDepot == null)
        {
            awaitingRallyPointSelection = false;
            rallySelectionDepot = null;
            return;
        }

        if (rallyClickTracker.Tick(dynamicMap, out GlobalPosition rallyPoint))
        {
            CompleteRallyPointSelection(rallyPoint);
        }
    }

    private DepotRallyState GetOrCreateRallyState(VehicleDepot depot)
    {
        if (!rallyStates.TryGetValue(depot, out DepotRallyState state))
        {
            state = new DepotRallyState();
            rallyStates[depot] = state;
        }

        return state;
    }
}
