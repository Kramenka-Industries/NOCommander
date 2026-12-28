using System.Collections.Generic;
using NuclearOption.Networking;
using RoadPathfinding;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Client half of the naval launch flow (M7, D9): lists the ships waiting in the Commander naval reserve, lets the
/// player pick one and a water rally point on the fullscreen map, then sends the <c>LaunchShip</c> intent. The
/// server (<see cref="CommanderNavalService"/>) owns the reserve take, the sea-lane entry search and the spawn.
/// No prices and no faction funds: the ship was paid for when it was produced.
/// </summary>
internal sealed class CommanderNavalPurchaseService
{
    private const float MaximumRallySnapMeters = 12000f;
    private const float StatusDurationSeconds = 7f;

    private readonly CommanderTacticalMapService tacticalMapService;
    private readonly CommanderMapClickTracker mapClickTracker = new();
    private readonly List<ShipDefinition> shipDefinitions = new();
    private readonly List<ShipDefinition> scratchShips = new();

    private ShipDefinition? pendingDefinition;
    private int selectedIndex;
    private float statusUntil;
    private string statusText = string.Empty;
    private bool restoreTacticalMap;
    private Rect selectionBlockingRect;

    internal static CommanderNavalPurchaseService? Instance { get; private set; }

    internal CommanderNavalPurchaseService(CommanderTacticalMapService tacticalMapService)
    {
        this.tacticalMapService = tacticalMapService;
        Instance = this;
    }

    internal IReadOnlyList<ShipDefinition> ShipDefinitions => shipDefinitions;
    internal ShipDefinition? SelectedDefinition => shipDefinitions.Count == 0
        ? null
        : shipDefinitions[Mathf.Clamp(selectedIndex, 0, shipDefinitions.Count - 1)];
    internal bool AwaitingRallySelection => pendingDefinition != null;
    internal string StatusText => Time.unscaledTime <= statusUntil ? statusText : string.Empty;

    internal void Activate()
    {
        RefreshDefinitions();
    }

    internal void Deactivate()
    {
        CancelRallySelection(showStatus: false);
    }

    internal void ResetSession()
    {
        pendingDefinition = null;
        shipDefinitions.Clear();
        selectedIndex = 0;
        statusUntil = 0f;
        statusText = string.Empty;
        restoreTacticalMap = false;
        selectionBlockingRect = default;
        mapClickTracker.Reset();
    }

    internal void TickActive()
    {
        RefreshReserveCounts();
        if (!AwaitingRallySelection)
        {
            return;
        }

        if (CommanderGameInput.CancelDown)
        {
            CancelRallySelection(showStatus: true);
            return;
        }

        if (!DynamicMap.mapMaximized)
        {
            CancelRallySelection(showStatus: true);
            return;
        }

        DynamicMap? map = SceneSingleton<DynamicMap>.i;
        if (map == null)
        {
            CancelRallySelection(showStatus: true);
            return;
        }

        Vector2 guiMouse = CommanderUiScale.ScreenToGui(Input.mousePosition);
        if (selectionBlockingRect.Contains(guiMouse))
        {
            mapClickTracker.Reset();
            return;
        }

        if (mapClickTracker.Tick(map, out GlobalPosition requestedRally))
        {
            CompleteLaunch(requestedRally);
        }
    }

    internal void SetSelectionBlockingRect(Rect rect)
    {
        selectionBlockingRect = rect;
    }

    internal void SelectDefinition(int index)
    {
        if (index >= 0 && index < shipDefinitions.Count)
        {
            selectedIndex = index;
        }
    }

    internal string GetDefinitionLabel(ShipDefinition definition)
    {
        int count = ReserveCount(definition);
        return $"{definition.unitName}\n{definition.shipType}  |  NAVAL RESERVE x{count}";
    }

    internal void BeginPurchase()
    {
        ShipDefinition? definition = SelectedDefinition;
        if (definition == null)
        {
            SetStatus("The naval reserve is empty. Produce a ship at a shipyard (Large Factory).");
            return;
        }

        if (ReserveCount(definition) <= 0)
        {
            SetStatus("That ship is not in the naval reserve.");
            return;
        }

        FactionHQ? localHq = CommanderGameAccess.GetLocalHq();
        if (localHq == null)
        {
            SetStatus("No friendly faction is available.");
            return;
        }

        if (!CommanderNavalService.HasSeaSpawnPoint(localHq))
        {
            SetStatus("This map has no deep water at a map edge to launch ships from.");
            return;
        }

        pendingDefinition = definition;
        restoreTacticalMap = tacticalMapService.IsOpen;
        tacticalMapService.OpenFullscreen();
        tacticalMapService.SuppressMapFollow = true;
        mapClickTracker.Reset();
        SetStatus("Select a water rally point on the fullscreen map. The ship enters at our sea spawn point on the map edge farthest from the enemy.");
    }

    internal void CancelRallySelection()
    {
        CancelRallySelection(showStatus: true);
    }

    private void CompleteLaunch(GlobalPosition requestedRally)
    {
        ShipDefinition? definition = pendingDefinition;
        if (definition == null)
        {
            CancelRallySelection(showStatus: true);
            return;
        }

        RoadNetwork? seaLanes = NetworkSceneSingleton<LevelInfo>.i?.seaLanes;
        if (seaLanes == null
            || !seaLanes.Exists()
            || !seaLanes.TryGetNearestPoint(requestedRally, out GlobalPosition rallyPoint, out _, out _)
            || FastMath.Distance(requestedRally, rallyPoint) > MaximumRallySnapMeters)
        {
            SetStatus("No navigable water is close enough to that rally point. Select open sea.");
            mapClickTracker.Reset();
            return;
        }

        string key = CommanderGameAccess.GetDefinitionKey(definition);
        CommanderStateService.RequestLaunchShip(key, rallyPoint);
        SetStatus($"{definition.unitName} launch ordered.");
        FinishRallySelection();
    }

    private void RefreshDefinitions()
    {
        ShipDefinition? previouslySelected = SelectedDefinition;
        shipDefinitions.Clear();
        CommanderState? state = CommanderStateService.LocalState;
        if (state != null)
        {
            for (int i = 0; i < state.Reserve.Count; i++)
            {
                CommanderReserveEntry entry = state.Reserve[i];
                if (entry.Count > 0
                    && CommanderGameAccess.TryResolveShipDefinition(entry.Definition, out ShipDefinition definition)
                    && !shipDefinitions.Contains(definition))
                {
                    shipDefinitions.Add(definition);
                }
            }
        }

        shipDefinitions.Sort(static (left, right) =>
        {
            int valueComparison = left.value.CompareTo(right.value);
            return valueComparison != 0
                ? valueComparison
                : string.Compare(left.unitName, right.unitName, System.StringComparison.OrdinalIgnoreCase);
        });
        int preservedIndex = previouslySelected == null ? -1 : shipDefinitions.IndexOf(previouslySelected);
        selectedIndex = preservedIndex >= 0
            ? preservedIndex
            : Mathf.Clamp(selectedIndex, 0, Mathf.Max(0, shipDefinitions.Count - 1));
    }

    private void RefreshReserveCounts()
    {
        // Keep the list in step with the synced reserve in both directions: produced ships appear, launched ships
        // disappear.
        scratchShips.Clear();
        CommanderState? state = CommanderStateService.LocalState;
        if (state != null)
        {
            for (int i = 0; i < state.Reserve.Count; i++)
            {
                CommanderReserveEntry entry = state.Reserve[i];
                if (entry.Count > 0
                    && CommanderGameAccess.TryResolveShipDefinition(entry.Definition, out ShipDefinition definition)
                    && !scratchShips.Contains(definition))
                {
                    scratchShips.Add(definition);
                }
            }
        }

        scratchShips.Sort(static (left, right) =>
        {
            int valueComparison = left.value.CompareTo(right.value);
            return valueComparison != 0
                ? valueComparison
                : string.Compare(left.unitName, right.unitName, System.StringComparison.OrdinalIgnoreCase);
        });

        bool changed = scratchShips.Count != shipDefinitions.Count;
        if (!changed)
        {
            for (int i = 0; i < scratchShips.Count; i++)
            {
                if (!ReferenceEquals(scratchShips[i], shipDefinitions[i]))
                {
                    changed = true;
                    break;
                }
            }
        }

        if (!changed)
        {
            return;
        }

        ShipDefinition? selected = SelectedDefinition;
        shipDefinitions.Clear();
        shipDefinitions.AddRange(scratchShips);
        int preservedIndex = selected == null ? -1 : shipDefinitions.IndexOf(selected);
        selectedIndex = preservedIndex >= 0
            ? preservedIndex
            : Mathf.Clamp(selectedIndex, 0, Mathf.Max(0, shipDefinitions.Count - 1));
    }

    private static int ReserveCount(ShipDefinition definition)
    {
        CommanderState? state = CommanderStateService.LocalState;
        return state == null
            ? 0
            : CommanderReserveService.CountOf(state, CommanderGameAccess.GetDefinitionKey(definition));
    }

    private void FinishRallySelection()
    {
        pendingDefinition = null;
        tacticalMapService.SuppressMapFollow = false;
        mapClickTracker.Reset();
        tacticalMapService.CloseFullscreen();
        if (restoreTacticalMap)
        {
            tacticalMapService.Open();
        }
        restoreTacticalMap = false;
    }

    private void CancelRallySelection(bool showStatus)
    {
        if (pendingDefinition == null)
        {
            return;
        }

        pendingDefinition = null;
        tacticalMapService.SuppressMapFollow = false;
        mapClickTracker.Reset();
        if (tacticalMapService.IsFullscreenOpen)
        {
            tacticalMapService.CloseFullscreen();
        }
        if (restoreTacticalMap)
        {
            tacticalMapService.Open();
        }
        restoreTacticalMap = false;
        if (showStatus)
        {
            SetStatus("Naval launch cancelled.");
        }
    }

    private void SetStatus(string text)
    {
        statusText = text;
        statusUntil = Time.unscaledTime + StatusDurationSeconds;
    }
}
