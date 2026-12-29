using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

internal sealed class CommanderInputController
{
    private readonly CommanderOverlayUi overlayUi;
    private readonly CommanderSelectionService selectionService;
    private readonly CommanderSpawnService spawnService;
    private readonly CommanderMarkerService markerService;
    private readonly CommanderMoveService moveService;
    private readonly CommanderTacticalMapService tacticalMapService;
    private readonly CommanderMobileEmplacementService mobileEmplacementService;
    private CommanderPovCrewUi? povCrewUi;

    private bool isDragging;
    private Vector2 dragStart;
    private const float DragThreshold = 8f;

    // Right-button drag = set facing (M11-C): the press is remembered and the release decides move or facing.
    private bool secondaryPressed;
    private Vector2 secondaryPressPosition;
    private const float DoubleClickSeconds = 0.35f;

    private Unit? lastClickedUnit;
    private float lastClickTime;
    private int lastGroupTapIndex = -1;
    private float lastGroupTapTime;

    internal static CommanderInputController? Instance { get; private set; }
    internal bool IsBoxSelecting => isDragging;
    internal Rect BoxSelectionScreenRect { get; private set; }

    internal CommanderInputController(
        CommanderOverlayUi overlayUi,
        CommanderSelectionService selectionService,
        CommanderSpawnService spawnService,
        CommanderMarkerService markerService,
        CommanderMoveService moveService,
        CommanderTacticalMapService tacticalMapService,
        CommanderMobileEmplacementService mobileEmplacementService)
    {
        this.overlayUi = overlayUi;
        this.selectionService = selectionService;
        this.spawnService = spawnService;
        this.markerService = markerService;
        this.moveService = moveService;
        this.tacticalMapService = tacticalMapService;
        this.mobileEmplacementService = mobileEmplacementService;
        Instance = this;
    }

    internal void SetPovCrewUi(CommanderPovCrewUi ui)
    {
        povCrewUi = ui;
    }

    internal void Tick()
    {
        if (CommanderNavalPurchaseService.Instance?.AwaitingRallySelection == true)
        {
            return;
        }

        if (spawnService.IsMapInteractionActive())
        {
            return;
        }

        Vector2 mousePosition = Input.mousePosition;
        if (povCrewUi?.ContainsScreenPoint(mousePosition) == true)
        {
            return;
        }

        // The pick modes come first (M12-B, O36): they own the mouse wherever the cursor is - on the world or on a
        // map - so a picked order can be pointed at the tactical map as well as at the ground.

        // Console-order target mode (M11-B): the order's key or cell arms it, a fresh RIGHT click on the point
        // sends the order (M12-A, D50: the right button is the order button), ESC cancels, and the left click that
        // picked the card can never confirm.
        CommanderOrderTargetService? orderTarget = CommanderOrderTargetService.Instance;
        if (orderTarget?.IsAwaitingTarget == true)
        {
            orderTarget.Tick();
            if (CommanderGameInput.CancelDown)
            {
                orderTarget.Cancel();
            }
            else if (orderTarget.ClickArmed
                && CommanderShortcutInput.IsUp(CommanderSettings.SecondaryAction)
                && !IsOverConfirmBlocker(mousePosition))
            {
                orderTarget.TryConfirmFromScreen(mousePosition);
            }

            return;
        }

        // Quick reinforce target mode (UI-3) owns the mouse the same way: one fresh right press places the target,
        // ESC cancels, and the click that picked the card cannot also confirm (M12-A).
        CommanderReinforceService? reinforce = CommanderReinforceService.Instance;
        if (reinforce?.IsAwaitingTarget == true)
        {
            reinforce.Tick();
            if (CommanderGameInput.CancelDown)
            {
                reinforce.Cancel();
            }
            else if (reinforce.ClickArmed
                && CommanderShortcutInput.IsUp(CommanderSettings.SecondaryAction)
                && !IsOverConfirmBlocker(mousePosition))
            {
                reinforce.TryConfirmFromScreen(mousePosition);
            }

            return;
        }

        // Trailer relocation pick (M11 mobile emplacements, M12-A): the relocation moves a unit, so it is an order -
        // a fresh right click places the new emplacement position and ESC cancels.
        if (mobileEmplacementService.AwaitingDestination)
        {
            mobileEmplacementService.TickDestinationPick();
            if (CommanderGameInput.CancelDown)
            {
                mobileEmplacementService.CancelRelocation();
            }
            else if (mobileEmplacementService.DestinationArmed
                && CommanderShortcutInput.IsUp(CommanderSettings.SecondaryAction)
                && !IsOverConfirmBlocker(mousePosition))
            {
                mobileEmplacementService.TrySetDestinationFromWorld(mousePosition);
            }

            return;
        }

        DynamicMap? dynamicMap = SceneSingleton<DynamicMap>.i;
        if (dynamicMap != null && tacticalMapService.IsCursorOnMap(mousePosition))
        {
            // Right-click on the docked or the fullscreen map = the same order as a right-click on the ground
            // (M11-C, O10; M12-B for the docking/geometry fix).
            HandleMapSecondaryClick(dynamicMap);
            return;
        }

        if (tacticalMapService.ContainsScreenPoint(mousePosition))
        {
            return;
        }

        HandleControlGroups();

        // Placement mode owns the mouse: LMB confirms, RMB cancels, nothing else (selection, box select, move).
        CommanderBuildService? build = CommanderBuildService.Instance;
        if (build?.IsPlacing == true)
        {
            if (CommanderShortcutInput.IsDown(CommanderSettings.SecondaryAction) || CommanderGameInput.CancelDown)
            {
                build.Cancel();
            }
            else if (CommanderShortcutInput.IsUp(CommanderSettings.PrimaryAction) && !overlayUi.ContainsScreenPoint(mousePosition))
            {
                build.Confirm();
            }

            return;
        }

        if (Input.GetKeyDown(KeyCode.Tab))
        {
            selectionService.CycleSelectionByType();
        }

        HandleBoxSelection(mousePosition);
        HandleSecondaryButton(mousePosition);
    }

    /// <summary>
    /// True when the cursor is over a HUD panel (so a pick-mode confirm must not fire there) - the tactical map's
    /// own map rectangle excepted, because pointing a picked order at the map is exactly what a map click does
    /// (M12-B).
    /// </summary>
    private bool IsOverConfirmBlocker(Vector2 mousePosition)
    {
        if (tacticalMapService.IsCursorOnMap(mousePosition))
        {
            return false;
        }

        return overlayUi.ContainsScreenPoint(mousePosition) || tacticalMapService.ContainsScreenPoint(mousePosition);
    }

    /// <summary>
    /// The right button has two meanings since M11-C: a click is a move/attack order, a **drag** is a facing order
    /// (units pivot to the dragged direction). The press is recorded and the release decides which it was.
    /// </summary>
    private void HandleSecondaryButton(Vector2 mousePosition)
    {
        if (CommanderShortcutInput.IsDown(CommanderSettings.SecondaryAction))
        {
            secondaryPressed = true;
            secondaryPressPosition = mousePosition;
            return;
        }

        if (!secondaryPressed || !CommanderShortcutInput.IsUp(CommanderSettings.SecondaryAction))
        {
            return;
        }

        secondaryPressed = false;
        if (Vector2.Distance(secondaryPressPosition, mousePosition) > DragThreshold)
        {
            HandleFacingDrag(secondaryPressPosition, mousePosition);
            return;
        }

        HandleSecondaryClick(mousePosition);
    }

    /// <summary>
    /// Right-drag = set facing (M11-C): the ground direction of the drag, from the press point to the release point,
    /// becomes the heading every selected ground unit pivots to.
    /// </summary>
    private void HandleFacingDrag(Vector2 from, Vector2 to)
    {
        if (selectionService.SelectedUnits.Count == 0)
        {
            return;
        }

        if (!CommanderGameAccess.TryRaycastWorldPosition(from, out GlobalPosition start)
            || !CommanderGameAccess.TryRaycastWorldPosition(to, out GlobalPosition end))
        {
            return;
        }

        Vector3 direction = end.AsVector3() - start.AsVector3();
        direction.y = 0f;
        if (direction.sqrMagnitude < 1f)
        {
            return;
        }

        float heading = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
        var unitIds = new List<uint>();
        for (int i = 0; i < selectionService.SelectedUnits.Count; i++)
        {
            Unit unit = selectionService.SelectedUnits[i];
            if (unit == null || unit.disabled || unit is not GroundVehicle || !CommanderGameAccess.ShouldAllowCommanderMove(unit))
            {
                continue;
            }

            uint unitId = unit.persistentID.Id;
            if (unitId != 0u && !unitIds.Contains(unitId))
            {
                unitIds.Add(unitId);
            }
        }

        if (unitIds.Count > 0)
        {
            CommanderStateService.RequestFaceUnits(unitIds, heading);
        }
    }

    /// <summary>
    /// Right-click on a map - the docked tactical map or the fullscreen one (M11-C, O10; M12-B, O36): a hostile icon
    /// under the map cursor is an attack order (like a right click on the enemy in the world, M11-C), otherwise the
    /// projected map point is a move order. Pick modes that consume map clicks (rally, naval spawn, the order and
    /// reinforce picks, a flare) return before this is reached, and the base game's own map waypoints are kept out
    /// of the way by <see cref="CommanderTacticalMapControlsPatch"/>.
    /// </summary>
    private void HandleMapSecondaryClick(DynamicMap dynamicMap)
    {
        if (!CommanderShortcutInput.IsDown(CommanderSettings.SecondaryAction)
            || selectionService.SelectedUnits.Count == 0)
        {
            return;
        }

        if (CommanderGameAccess.TryGetHostileAtMapCursor(Input.mousePosition, CommanderGameAccess.GetLocalHq(), out Unit hostile))
        {
            moveService.TryIssueAttackUnitOrder(hostile);
            return;
        }

        if (!dynamicMap.TryGetCursorCoordinates(out GlobalPosition point))
        {
            return;
        }

        moveService.TryIssueMapMoveOrder(point);
    }

    private void HandleBoxSelection(Vector2 mousePosition)
    {
        if (CommanderShortcutInput.IsDown(CommanderSettings.PrimaryAction))
        {
            if (!overlayUi.ContainsScreenPoint(mousePosition))
            {
                dragStart = mousePosition;
                isDragging = false;
            }
        }

        if (CommanderShortcutInput.IsPressed(CommanderSettings.PrimaryAction))
        {
            if (!overlayUi.ContainsScreenPoint(mousePosition))
            {
                if (!isDragging && Vector2.Distance(mousePosition, dragStart) > DragThreshold)
                {
                    isDragging = true;
                }
            }

            if (isDragging)
            {
                float xMin = Mathf.Min(dragStart.x, mousePosition.x);
                float xMax = Mathf.Max(dragStart.x, mousePosition.x);
                float yMin = Mathf.Min(dragStart.y, mousePosition.y);
                float yMax = Mathf.Max(dragStart.y, mousePosition.y);
                BoxSelectionScreenRect = new Rect(xMin, yMin, xMax - xMin, yMax - yMin);
            }
        }

        if (CommanderShortcutInput.IsUp(CommanderSettings.PrimaryAction))
        {
            if (isDragging)
            {
                selectionService.SelectUnitsInScreenRect(BoxSelectionScreenRect);
                isDragging = false;
            }
            else
            {
                HandlePrimaryClick(mousePosition);
            }
        }
    }

    /// <summary>
    /// Control groups 0-9 (D40/U15): Ctrl+digit binds the selection, Shift+Ctrl+digit adds the selection to the
    /// group instead of replacing it, digit alone recalls it and a double tap jumps the camera to it. The ten slots
    /// map to the keyboard in reading order - slot 0 is the 1 key and slot 9 is the 0 key.
    /// </summary>
    private void HandleControlGroups()
    {
        bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        bool shift = CommanderShortcutInput.IsPressed(CommanderSettings.AddToSelection);
        for (int i = 0; i < 10; i++)
        {
            KeyCode key = i < 9 ? KeyCode.Alpha1 + i : KeyCode.Alpha0;
            if (!Input.GetKeyDown(key))
            {
                continue;
            }

            if (ctrl)
            {
                selectionService.AssignControlGroup(i, shift);
            }
            else
            {
                float now = Time.unscaledTime;
                bool doubleTap = lastGroupTapIndex == i && now - lastGroupTapTime <= DoubleClickSeconds;
                lastGroupTapIndex = i;
                lastGroupTapTime = now;
                selectionService.RecallControlGroup(i);
                if (doubleTap)
                {
                    CommanderCameraFollowService.Instance?.CenterOnSelection();
                }
            }
        }
    }

    private void HandlePrimaryClick(Vector2 mousePosition)
    {
        if (overlayUi.ContainsScreenPoint(mousePosition))
        {
            return;
        }

        if (spawnService.AwaitingRallyPointSelection)
        {
            spawnService.TrySetRallyPointFromWorld(mousePosition);
            return;
        }

        bool additive = CommanderShortcutInput.IsPressed(CommanderSettings.AddToSelection);
        bool sameType = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);

        // A pending build footprint is selectable as its own selection kind (UI-3).
        if (!additive && !sameType && CommanderBuildOrderService.TryGetPendingOrderAtScreenPoint(mousePosition, out CommanderPendingBuildEntry pendingOrder))
        {
            selectionService.SelectPendingOrder(pendingOrder.OrderId);
            return;
        }

        Unit? clickedUnit = null;
        if (markerService.TryGetMarkerUnitAt(mousePosition, out Unit markerUnit))
        {
            clickedUnit = markerUnit;
        }
        else if (CommanderGameAccess.TryRaycastSelectableUnit(mousePosition, out Unit worldUnit))
        {
            clickedUnit = worldUnit;
        }

        if (clickedUnit != null)
        {
            float now = Time.unscaledTime;
            bool doubleClick = ReferenceEquals(clickedUnit, lastClickedUnit) && now - lastClickTime <= DoubleClickSeconds;
            lastClickedUnit = clickedUnit;
            lastClickTime = now;
            if (sameType || doubleClick)
            {
                // Ctrl+click and double-click both mean "every friendly unit of this type on screen" (D40/U15;
                // the screen-scoped reading of the schema's "select all of same type").
                selectionService.SelectUnitsOfTypeOnScreen(clickedUnit);
            }
            else
            {
                selectionService.SelectUnit(clickedUnit, additive);
            }

            CommanderCameraFollowService.Instance?.CenterOnSelectionIfFollowing();
            return;
        }

        lastClickedUnit = null;
        if (!additive)
        {
            selectionService.DeselectAll();
        }
    }

    private void HandleSecondaryClick(Vector2 mousePosition)
    {
        if (overlayUi.ContainsScreenPoint(mousePosition))
        {
            return;
        }

        // Right-click on a planned footprint is a build command (owner report after M11-K): the selected builder
        // takes the order, and with no builder selected the closest free one does (builderId 0). Either way that
        // builder drives to the site and constructs it - right-clicking the footprint is the same command as the
        // selection card's BUILD HERE.
        if (CommanderBuildOrderService.TryGetPendingOrderAtScreenPoint(mousePosition, out CommanderPendingBuildEntry pendingOrder))
        {
            uint builderId = selectionService.TryGetSelectedBuilder(out Unit builder) ? builder.persistentID.Id : 0u;
            CommanderStateService.RequestAssignBuilderToOrder(pendingOrder.OrderId, builderId);
            return;
        }

        // Right-click with a builder on a destroyed Commander building is a rebuild order (M11-U): the same
        // structure, the same spot and yaw, the builder that was selected raising it again for its price.
        if (selectionService.TryGetSelectedBuilder(out Unit repairBuilder))
        {
            uint builderId = repairBuilder.persistentID.Id;

            // Right-click with a builder on a wreck is a salvage order (M13, D51): the builder drives there and
            // recycles the wreck for 20% of its unit price. It wins over the ruin/repair checks because a wreck is a
            // specific object under the cursor, not a spot on the ground.
            if (CommanderGameAccess.TryRaycastWreck(mousePosition, out Wreckage wreck))
            {
                CommanderStateService.RequestSalvageWreck(builderId, wreck.transform.GlobalPosition());
                return;
            }

            if (CommanderGameAccess.TryRaycastWorldPosition(mousePosition, out GlobalPosition hitPoint)
                && CommanderRuinService.TryGetRuinAt(hitPoint.ToLocalPosition(), out CommanderRuinService.Ruin ruin))
            {
                CommanderStateService.RequestRebuildStructure(ruin.BuildingKey, ruin.ProductKey, ruin.Position, ruin.Yaw, builderId);
                return;
            }

            // Right-click with a builder on a damaged friendly structure is a repair order (M11-V): the builder
            // drives there and the base game's own repair tick heals it slowly.
            if (CommanderGameAccess.TryRaycastFriendlyRepairable(mousePosition, CommanderGameAccess.GetLocalHq(), out Unit damaged))
            {
                CommanderStateService.RequestRepairUnit(builderId, damaged.persistentID.Id);
                return;
            }
        }

        // Right-click with an empty tractor or flatbed on a matching trailer or container is a LOAD order (M17,
        // O51): it fast-moves there when out of reach, and Shift queues the load behind the current orders.
        if (CommanderMobileEmplacementService.Instance != null
            && CommanderGameAccess.TryRaycastFriendlyUnit(mousePosition, CommanderGameAccess.GetLocalHq(), out Unit friendlyTarget)
            && moveService.TryIssueLoadOrder(friendlyTarget))
        {
            return;
        }

        // Right-click on an enemy is an "attack this unit" order, not a move (M11-C, O6).
        if (CommanderGameAccess.TryRaycastHostileUnit(mousePosition, CommanderGameAccess.GetLocalHq(), out Unit hostile))
        {
            moveService.TryIssueAttackUnitOrder(hostile);
            return;
        }

        moveService.TryIssueMoveOrder(mousePosition);
    }
}
