using System;
using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

internal sealed class CommanderSelectionService
{
    private readonly List<Unit> selectedUnits = new();
    private DynamicMap? boundMap;
    private Unit? commanderDetailUnit;
    private uint selectedPendingOrderId;
    private Unit? lastIdleUnit;

    internal IReadOnlyList<Unit> SelectedUnits => selectedUnits;
    internal static CommanderSelectionService? Instance { get; private set; }

    /// <summary>The pending factory order selected by clicking its amber footprint, or 0 (UI-3).</summary>
    internal uint SelectedPendingOrderId => selectedPendingOrderId;

    internal bool HasPendingOrder => selectedPendingOrderId != 0u;

    private readonly List<Unit>[] controlGroups = new List<Unit>[9];

    internal CommanderSelectionService()
    {
        Instance = this;
        for (int i = 0; i < controlGroups.Length; i++)
        {
            controlGroups[i] = new List<Unit>();
        }
    }
    internal Unit? FocusedSelection => GetDetailTargetUnit();

    internal void Activate()
    {
        commanderDetailUnit = null;
        selectedPendingOrderId = 0u;
        lastIdleUnit = null;
        BindMap();
        DeselectAll();
    }

    internal void Deactivate()
    {
        DeselectAll();
        ClearCommanderDetailUnit();
        CommanderGameAccess.RaiseFollowingUnitSet(null);
        UnbindMap();
    }

    internal void Tick()
    {
        BindMap();
        PruneDisabledUnits();
        PrunePendingOrderSelection();
        SyncDetailUi();
    }

    internal void ResetSession()
    {
        DeselectAll();
        selectedPendingOrderId = 0u;
        lastIdleUnit = null;
        for (int i = 0; i < controlGroups.Length; i++)
        {
            controlGroups[i].Clear();
        }

        UnbindMap();
    }

    /// <summary>Selects a pending factory order (a third selection kind beside units and buildings, UI-3).</summary>
    internal void SelectPendingOrder(uint orderId)
    {
        if (orderId == 0u)
        {
            return;
        }

        selectedUnits.Clear();
        SceneSingleton<DynamicMap>.i?.DeselectAllIcons();
        selectedPendingOrderId = orderId;
        SyncDetailUi();
    }

    internal bool CanDeleteSelection
    {
        get
        {
            FactionHQ? localHq = CommanderGameAccess.GetLocalHq();
            if (selectedUnits.Count == 0 || localHq == null)
            {
                return false;
            }

            for (int i = 0; i < selectedUnits.Count; i++)
            {
                if (!CommanderGameAccess.IsFriendlyUnit(selectedUnits[i], localHq))
                {
                    return false;
                }
            }
            return true;
        }
    }

    internal void DeleteSelectedUnits()
    {
        if (selectedUnits.Count == 0)
        {
            return;
        }

        List<Unit> unitsToDelete = new(selectedUnits);
        DeselectAll();
        for (int i = 0; i < unitsToDelete.Count; i++)
        {
            Unit unit = unitsToDelete[i];
            if (!CommanderGameAccess.IsFriendlyUnit(unit, CommanderGameAccess.GetLocalHq()))
            {
                continue;
            }

            unit.DisableUnit();
        }
    }

    internal bool IsSelected(Unit unit)
    {
        return selectedUnits.Contains(unit);
    }

    internal void SelectUnit(Unit unit, bool additive)
    {
        FactionHQ? localHq = CommanderGameAccess.GetLocalHq();
        if (!CommanderGameAccess.ShouldAllowCommanderSelection(unit, localHq))
        {
            return;
        }

        DynamicMap? dynamicMap = SceneSingleton<DynamicMap>.i;
        if (dynamicMap == null)
        {
            return;
        }

        selectedPendingOrderId = 0u;
        if (!additive)
        {
            selectedUnits.Clear();
            dynamicMap.DeselectAllIcons();
        }

        dynamicMap.SelectIcon(unit);
    }

    internal void SelectUnitsInScreenRect(Rect screenRect)
    {
        Camera? camera = SceneSingleton<CameraStateManager>.i?.mainCamera;
        FactionHQ? localHq = CommanderGameAccess.GetLocalHq();
        if (camera == null || localHq == null || localHq.factionUnits == null)
        {
            return;
        }

        selectedPendingOrderId = 0u;
        selectedUnits.Clear();
        SceneSingleton<DynamicMap>.i?.DeselectAllIcons();

        foreach (PersistentID unitId in localHq.factionUnits)
        {
            if (!unitId.TryGetUnit(out Unit unit))
            {
                continue;
            }

            if (!CommanderGameAccess.ShouldAllowCommanderSelection(unit, localHq))
            {
                continue;
            }

            Vector3 screenPos = camera.WorldToScreenPoint(unit.transform.position);
            if (screenPos.z <= 0f)
            {
                continue;
            }

            if (screenRect.Contains(new Vector2(screenPos.x, screenPos.y)))
            {
                SelectUnit(unit, true);
            }
        }
    }

    /// <summary>
    /// Double-click selection (UI-3): every friendly unit of the same type as <paramref name="reference"/> that is
    /// currently on screen. Same definition key, so variants of the same vehicle count together.
    /// </summary>
    internal void SelectUnitsOfTypeOnScreen(Unit reference)
    {
        Camera? camera = SceneSingleton<CameraStateManager>.i?.mainCamera;
        FactionHQ? localHq = CommanderGameAccess.GetLocalHq();
        if (camera == null || localHq == null || localHq.factionUnits == null || reference == null)
        {
            return;
        }

        string key = CommanderGameAccess.GetDefinitionKey(reference.definition);
        if (key.Length == 0)
        {
            return;
        }

        DeselectAll();
        foreach (PersistentID unitId in localHq.factionUnits)
        {
            if (!unitId.TryGetUnit(out Unit unit) || unit == null || unit.disabled)
            {
                continue;
            }

            if (!CommanderGameAccess.ShouldAllowCommanderSelection(unit, localHq)
                || !string.Equals(CommanderGameAccess.GetDefinitionKey(unit.definition), key, StringComparison.Ordinal))
            {
                continue;
            }

            Vector3 screen = camera.WorldToScreenPoint(unit.transform.position);
            if (screen.z <= 0f || screen.x < 0f || screen.x > Screen.width || screen.y < 0f || screen.y > Screen.height)
            {
                continue;
            }

            SelectUnit(unit, true);
        }

        CommanderCameraFollowService.Instance?.CenterOnSelectionIfFollowing();
    }

    /// <summary>Tab cycle (UI-3): selects the next idle friendly unit, moving the camera to it.</summary>
    internal bool SelectNextIdleUnit()
    {
        FactionHQ? localHq = CommanderGameAccess.GetLocalHq();
        if (localHq?.factionUnits == null)
        {
            return false;
        }

        var candidates = new List<Unit>();
        foreach (PersistentID unitId in localHq.factionUnits)
        {
            if (unitId.TryGetUnit(out Unit unit)
                && unit != null
                && !unit.disabled
                && CommanderGameAccess.ShouldAllowCommanderMove(unit)
                && IsIdleUnit(unit))
            {
                candidates.Add(unit);
            }
        }

        if (candidates.Count == 0)
        {
            return false;
        }

        int nextIndex = 0;
        if (lastIdleUnit != null)
        {
            int current = candidates.IndexOf(lastIdleUnit);
            if (current >= 0)
            {
                nextIndex = (current + 1) % candidates.Count;
            }
        }

        Unit next = candidates[nextIndex];
        lastIdleUnit = next;
        DeselectAll();
        SelectUnit(next, true);
        CommanderCameraFollowService.Instance?.CenterOnSelection();
        return true;
    }

    /// <summary>The first selected unit that can build (CEV / jackknife), for right-click reassignment (UI-3).</summary>
    internal bool TryGetSelectedBuilder(out Unit builder)
    {
        builder = null!;
        for (int i = 0; i < selectedUnits.Count; i++)
        {
            if (CommanderConstructionService.IsBuilder(selectedUnits[i]))
            {
                builder = selectedUnits[i];
                return true;
            }
        }

        return false;
    }

    private static bool IsIdleUnit(Unit unit)
    {
        if (unit is GroundVehicle vehicle && vehicle.NetworkholdPosition)
        {
            return true;
        }

        if (!CommanderGameAccess.TryGetCurrentCommandPosition(unit, out GlobalPosition destination))
        {
            return true;
        }

        return CommanderGameAccess.HorizontalDistance(unit.transform.position, destination.ToLocalPosition()) <= 15f;
    }

    private void PrunePendingOrderSelection()
    {
        if (selectedPendingOrderId == 0u)
        {
            return;
        }

        CommanderState? state = CommanderStateService.LocalState;
        if (state != null)
        {
            for (int i = 0; i < state.PendingBuilds.Count; i++)
            {
                if (state.PendingBuilds[i].OrderId == selectedPendingOrderId)
                {
                    return;
                }
            }
        }

        selectedPendingOrderId = 0u;
        SyncDetailUi();
    }

    internal int ControlGroupCount => controlGroups.Length;

    /// <summary>
    /// Live unit count of a control group, after pruning any that died. The group card reads this so a group that
    /// lost all its units shows as empty instead of a stale number.
    /// </summary>
    internal int GetControlGroupCount(int groupIndex)
    {
        if (groupIndex < 0 || groupIndex >= controlGroups.Length)
        {
            return 0;
        }

        List<Unit> group = controlGroups[groupIndex];
        for (int i = group.Count - 1; i >= 0; i--)
        {
            if (group[i] == null || group[i].disabled)
            {
                group.RemoveAt(i);
            }
        }

        return group.Count;
    }

    internal void AssignControlGroup(int groupIndex)
    {
        if (groupIndex < 0 || groupIndex >= controlGroups.Length)
        {
            return;
        }

        controlGroups[groupIndex].Clear();
        controlGroups[groupIndex].AddRange(selectedUnits);
    }

    internal void RecallControlGroup(int groupIndex)
    {
        if (groupIndex < 0 || groupIndex >= controlGroups.Length)
        {
            return;
        }

        List<Unit> group = controlGroups[groupIndex];
        for (int i = group.Count - 1; i >= 0; i--)
        {
            if (group[i] == null || group[i].disabled)
            {
                group.RemoveAt(i);
            }
        }

        if (group.Count == 0)
        {
            return;
        }

        DeselectAll();
        for (int i = 0; i < group.Count; i++)
        {
            SelectUnit(group[i], true);
        }

        CommanderCameraFollowService.Instance?.CenterOnSelectionIfFollowing();
    }

    internal void DeselectAll()
    {
        SceneSingleton<DynamicMap>.i?.DeselectAllIcons();
        selectedUnits.Clear();
        selectedPendingOrderId = 0u;
        NotifyCoverageSelectionChanged();
        SyncDetailUi();
    }

    private void BindMap()
    {
        DynamicMap? dynamicMap = SceneSingleton<DynamicMap>.i;
        if (dynamicMap == boundMap || dynamicMap == null)
        {
            return;
        }

        UnbindMap();
        boundMap = dynamicMap;
        boundMap.onUnitSelected += OnUnitSelected;
        boundMap.onUnitDeselected += OnUnitDeselected;
        boundMap.onAllDeselected += OnAllDeselected;
    }

    private void UnbindMap()
    {
        if (boundMap == null)
        {
            return;
        }

        boundMap.onUnitSelected -= OnUnitSelected;
        boundMap.onUnitDeselected -= OnUnitDeselected;
        boundMap.onAllDeselected -= OnAllDeselected;
        boundMap = null;
        selectedUnits.Clear();
    }

    private void OnUnitSelected(Unit unit)
    {
        FactionHQ? localHq = CommanderGameAccess.GetLocalHq();
        if (!CommanderGameAccess.ShouldAllowCommanderSelection(unit, localHq))
        {
            return;
        }

        if (!selectedUnits.Contains(unit))
        {
            selectedUnits.Add(unit);
        }

        NotifyCoverageSelectionChanged();
        SyncDetailUi();
    }

    private void OnUnitDeselected(Unit unit)
    {
        selectedUnits.Remove(unit);
        NotifyCoverageSelectionChanged();
        SyncDetailUi();
    }

    private void OnAllDeselected()
    {
        selectedUnits.Clear();
        NotifyCoverageSelectionChanged();
        SyncDetailUi();
    }

    private void NotifyCoverageSelectionChanged()
    {
    }

    private void PruneDisabledUnits()
    {
        bool selectionChanged = false;
        for (int i = selectedUnits.Count - 1; i >= 0; i--)
        {
            Unit unit = selectedUnits[i];
            if (unit == null || unit.disabled)
            {
                selectedUnits.RemoveAt(i);
                selectionChanged = true;
            }
        }

        if (selectionChanged)
        {
            NotifyCoverageSelectionChanged();
        }

    }

    private void SyncDetailUi()
    {
        Unit? targetUnit = GetDetailTargetUnit();
        if (ReferenceEquals(targetUnit, commanderDetailUnit))
        {
            return;
        }

        ClearCommanderDetailUnit();
        commanderDetailUnit = targetUnit;

        if (commanderDetailUnit == null)
        {
            CommanderGameAccess.RaiseFollowingUnitSet(null);
            return;
        }

        CommanderGameAccess.RaiseFollowingUnitSet(commanderDetailUnit);
    }

    private Unit? GetDetailTargetUnit()
    {
        for (int i = selectedUnits.Count - 1; i >= 0; i--)
        {
            Unit unit = selectedUnits[i];
            if (unit != null && !unit.disabled)
            {
                return unit;
            }
        }

        return null;
    }

    private void ClearCommanderDetailUnit()
    {
        if (commanderDetailUnit == null)
        {
            return;
        }

        commanderDetailUnit = null;
    }

}
