using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;

namespace NuclearOptionCommander;

internal sealed class CommanderSelectionService
{
    private const float MapIconFailureLogIntervalSeconds = 10f;

    private readonly List<Unit> selectedUnits = new();
    private static float nextMapIconFailureLogAt;
    private DynamicMap? boundMap;
    private Unit? commanderDetailUnit;
    private uint selectedPendingOrderId;

    internal IReadOnlyList<Unit> SelectedUnits => selectedUnits;
    internal static CommanderSelectionService? Instance { get; private set; }

    /// <summary>The pending factory order selected by clicking its amber footprint, or 0 (UI-3).</summary>
    internal uint SelectedPendingOrderId => selectedPendingOrderId;

    internal bool HasPendingOrder => selectedPendingOrderId != 0u;

    /// <summary>Ten control groups (0-9, D40/U15): slot 0 is the 1 key, slot 9 is the 0 key.</summary>
    private readonly List<Unit>[] controlGroups = new List<Unit>[10];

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
        DeselectAllMapIcons();
        selectedPendingOrderId = orderId;
        SyncDetailUi();
    }

    internal bool IsSelected(Unit unit)
    {
        return selectedUnits.Contains(unit);
    }

    /// <summary>
    /// Selects a unit. With <paramref name="additive"/> (Shift) a unit already selected is **removed** instead
    /// (D40/U15: Shift+click adds or removes), which makes Shift+click a toggle rather than an add-only chord.
    /// </summary>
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
        if (additive && selectedUnits.Contains(unit))
        {
            DeselectMapIcon(dynamicMap, unit);
            selectedUnits.Remove(unit);
            SyncDetailUi();
            return;
        }

        if (!additive)
        {
            selectedUnits.Clear();
            DeselectAllMapIcons();
        }

        SelectMapIcon(dynamicMap, unit);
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
        DeselectAllMapIcons();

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

    /// <summary>
    /// Tab: cycles the selection by unit type (D40/U15 "cycle selection by type"). The types present among the
    /// player's commandable units are ordered by definition key; Tab moves to the next type after the one
    /// currently focused and selects every friendly unit of that type on screen, centring the camera on it.
    /// </summary>
    internal bool CycleSelectionByType()
    {
        FactionHQ? localHq = CommanderGameAccess.GetLocalHq();
        if (localHq?.factionUnits == null)
        {
            return false;
        }

        var keys = new List<string>();
        for (int i = 0; i < localHq.factionUnits.Count; i++)
        {
            if (!localHq.factionUnits[i].TryGetUnit(out Unit unit)
                || unit == null
                || unit.disabled
                || !CommanderGameAccess.ShouldAllowCommanderSelection(unit, localHq))
            {
                continue;
            }

            string key = CommanderGameAccess.GetDefinitionKey(unit.definition);
            if (key.Length > 0 && !keys.Contains(key))
            {
                keys.Add(key);
            }
        }

        if (keys.Count == 0)
        {
            return false;
        }

        keys.Sort(StringComparer.Ordinal);
        string currentKey = string.Empty;
        Unit? focused = FocusedSelection;
        if (focused != null)
        {
            currentKey = CommanderGameAccess.GetDefinitionKey(focused.definition);
        }

        int currentIndex = keys.IndexOf(currentKey);
        string nextKey = keys[(currentIndex + 1) % keys.Count];

        Unit? reference = null;
        for (int i = 0; i < localHq.factionUnits.Count; i++)
        {
            if (localHq.factionUnits[i].TryGetUnit(out Unit unit)
                && unit != null
                && !unit.disabled
                && string.Equals(CommanderGameAccess.GetDefinitionKey(unit.definition), nextKey, StringComparison.Ordinal))
            {
                reference = unit;
                break;
            }
        }

        if (reference == null)
        {
            return false;
        }

        SelectUnitsOfTypeOnScreen(reference);
        CommanderCameraFollowService.Instance?.CenterOnSelection();
        return true;
    }

    /// <summary>
    /// Ctrl+left click on a tactical-map icon (M12-C, O37): every friendly unit of the same type on the map. The map
    /// icons are the whole faction's picture, so unlike the screen-scoped world selection this is not limited to what
    /// the camera sees.
    /// </summary>
    internal void SelectUnitsOfTypeOnMap(Unit reference)
    {
        FactionHQ? localHq = CommanderGameAccess.GetLocalHq();
        if (localHq == null || localHq.factionUnits == null || reference == null)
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

            SelectUnit(unit, true);
        }

        CommanderCameraFollowService.Instance?.CenterOnSelectionIfFollowing();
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

    /// <summary>
    /// Binds the current selection to a control group (Ctrl+digit). With <paramref name="add"/> (Shift+Ctrl+digit)
    /// the selection is **added** to the group instead of replacing it (D40/U15).
    /// </summary>
    internal void AssignControlGroup(int groupIndex, bool add = false)
    {
        if (groupIndex < 0 || groupIndex >= controlGroups.Length)
        {
            return;
        }

        List<Unit> group = controlGroups[groupIndex];
        if (!add)
        {
            group.Clear();
        }
        else
        {
            for (int i = group.Count - 1; i >= 0; i--)
            {
                if (group[i] == null || group[i].disabled)
                {
                    group.RemoveAt(i);
                }
            }
        }

        for (int i = 0; i < selectedUnits.Count; i++)
        {
            Unit unit = selectedUnits[i];
            if (unit != null && !unit.disabled && !group.Contains(unit))
            {
                group.Add(unit);
            }
        }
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
        DeselectAllMapIcons();
        selectedUnits.Clear();
        selectedPendingOrderId = 0u;
        NotifyCoverageSelectionChanged();
        SyncDetailUi();
    }

    /// <summary>
    /// Clears the base game's map icon highlight. The game's own <c>DynamicMap.DeselectAllIcons</c> walks every
    /// icon and touches its UI graphic, which throws a NullReferenceException when the icons are already torn
    /// down - during a mission unload or a map rebuild (owner log: <c>MapIcon.HighlightIcon</c> ->
    /// <c>Graphic.set_color</c> on the scene-change and session-reset paths). The selection is the mod's own state
    /// and the icons are only its highlight, so a failing icon must never stop the deselect.
    /// </summary>
    private static void DeselectAllMapIcons()
    {
        DynamicMap? dynamicMap = SceneSingleton<DynamicMap>.i;
        if (dynamicMap == null || !IsMapAlive())
        {
            return;
        }

        try
        {
            dynamicMap.DeselectAllIcons();
        }
        catch (Exception exception)
        {
            LogMapIconFailure("deselect all", exception);
        }
    }

    private static void DeselectMapIcon(DynamicMap dynamicMap, Unit unit)
    {
        if (unit == null || !IsMapAlive())
        {
            return;
        }

        try
        {
            dynamicMap.DeselectIcon(unit);
        }
        catch (Exception exception)
        {
            LogMapIconFailure("deselect", exception);
        }
    }

    private static void SelectMapIcon(DynamicMap dynamicMap, Unit unit)
    {
        if (unit == null || !IsMapAlive())
        {
            return;
        }

        try
        {
            dynamicMap.SelectIcon(unit);
        }
        catch (Exception exception)
        {
            LogMapIconFailure("select", exception);
        }
    }

    /// <summary>
    /// False while the game is loading a scene, when the map and its icons are being replaced and touching them is
    /// what throws.
    /// </summary>
    private static bool IsMapAlive()
    {
        return !NetworkManagerNuclearOption.IsLoadingScene;
    }

    private static void LogMapIconFailure(string action, Exception exception)
    {
        if (Time.unscaledTime < nextMapIconFailureLogAt)
        {
            return;
        }

        nextMapIconFailureLogAt = Time.unscaledTime + MapIconFailureLogIntervalSeconds;
        CommanderPlugin.Log.LogWarning($"Commander selection: map icon {action} failed: {exception.Message}");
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
