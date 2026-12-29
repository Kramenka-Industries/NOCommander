using HarmonyLib;
using System.Reflection;
using UnityEngine;
using System.Collections.Generic;
using NuclearOption.Networking;

namespace NuclearOptionCommander;

internal sealed class CommanderMoveService
{
    private const float GroundFormationSpacingMeters = 25f;
    private const float ShipFormationSpacingMeters = 80f;

    private static readonly MethodInfo? RearmVehicleWaitMethod = AccessTools.Method(typeof(RearmVehicleAI), "Wait");
    private static readonly MethodInfo? RearmVehicleRestockMethod = AccessTools.Method(typeof(RearmVehicleAI), "DriveToRestock");

    private readonly CommanderSelectionService selectionService;
    private readonly HashSet<Unit> stoppedUnits = new();
    private readonly Dictionary<Unit, GlobalPosition> playerDestinations = new();

    internal static CommanderMoveService? Instance { get; private set; }

    internal bool HasCommandableSelection
    {
        get
        {
            for (int i = 0; i < selectionService.SelectedUnits.Count; i++)
            {
                if (CommanderGameAccess.ShouldAllowCommanderMove(selectionService.SelectedUnits[i]))
                {
                    return true;
                }
            }
            return false;
        }
    }

    internal CommanderMoveService(CommanderSelectionService selectionService)
    {
        this.selectionService = selectionService;
        Instance = this;
    }

    /// <summary>One unit and the point it should drive to, out of a selection and a clicked point.</summary>
    internal struct MoveTarget
    {
        internal Unit Unit;
        internal GlobalPosition Destination;
    }

    /// <summary>
    /// Right-click (M11-A, D40/U15): a plain click replaces the selection's orders, Shift+click appends behind the
    /// current ones. The order goes to the server as one <c>QueueOrder</c> intent carrying the unit ids - the
    /// server owns the queue loop (D2), so a single move order travels the same way as a queued one.
    /// </summary>
    internal void TryIssueMoveOrder(Vector2 screenPosition)
    {
        if (selectionService.SelectedUnits.Count == 0)
        {
            return;
        }

        bool hasGroundDestination = CommanderGameAccess.TryRaycastWorldPosition(screenPosition, out GlobalPosition groundDestination);
        bool hasWaterDestination = CommanderGameAccess.TryRaycastWaterPosition(screenPosition, out GlobalPosition waterDestination);
        if (!hasGroundDestination && !hasWaterDestination)
        {
            return;
        }

        var unitIds = new List<uint>();
        for (int i = 0; i < selectionService.SelectedUnits.Count; i++)
        {
            Unit unit = selectionService.SelectedUnits[i];
            if (unit == null || unit.disabled || !CommanderGameAccess.ShouldAllowCommanderMove(unit))
            {
                continue;
            }

            uint unitId = unit.persistentID.Id;
            if (unitId != 0u && !unitIds.Contains(unitId))
            {
                unitIds.Add(unitId);
            }
        }

        if (unitIds.Count == 0)
        {
            return;
        }

        bool append = CommanderShortcutInput.IsPressed(CommanderSettings.AddToSelection);
        CommanderStateService.RequestQueueOrder(
            unitIds,
            CommanderOrderKind.Move,
            groundDestination,
            hasGroundDestination,
            waterDestination,
            hasWaterDestination,
            append);
    }

    /// <summary>
    /// Right-click on an enemy (M11-C, O6): an "attack this unit" order for the commandable part of the selection.
    /// The order names the unit on the wire (the target unit id) and the queue follows and engages it; Shift appends
    /// behind the current orders like any other order.
    /// </summary>
    internal void TryIssueAttackUnitOrder(Unit? target)
    {
        if (target == null || target.disabled || selectionService.SelectedUnits.Count == 0)
        {
            return;
        }

        var unitIds = new List<uint>();
        for (int i = 0; i < selectionService.SelectedUnits.Count; i++)
        {
            Unit unit = selectionService.SelectedUnits[i];
            if (unit == null || unit.disabled || !CommanderGameAccess.ShouldAllowCommanderMove(unit) || unit is not GroundVehicle)
            {
                continue;
            }

            uint unitId = unit.persistentID.Id;
            if (unitId != 0u && !unitIds.Contains(unitId))
            {
                unitIds.Add(unitId);
            }
        }

        if (unitIds.Count == 0)
        {
            return;
        }

        GlobalPosition point = target.transform.GlobalPosition();
        CommanderStateService.RequestQueueOrder(
            unitIds,
            CommanderOrderKind.Attack,
            point,
            true,
            point,
            true,
            CommanderShortcutInput.IsPressed(CommanderSettings.AddToSelection),
            0f,
            target.persistentID.Id);
    }

    /// <summary>
    /// Right-click with an empty tractor or flatbed on a matching trailer or container (M17, O51): queue a LOAD
    /// order for every selected hauler that can take it. Shift appends it behind the current orders, and a payload
    /// out of reach makes the hauler fast-move there on the road network first. Returns true when at least one
    /// hauler took the order, so the input controller does not fall through to a move order.
    /// </summary>
    internal bool TryIssueLoadOrder(Unit? payload)
    {
        CommanderMobileEmplacementService? emplacement = CommanderMobileEmplacementService.Instance;
        if (emplacement == null || payload == null || payload.disabled || selectionService.SelectedUnits.Count == 0)
        {
            return false;
        }

        if (!CommanderMobileEmplacementService.IsPayloadUnit(payload) || !emplacement.IsMoveablePayload(payload))
        {
            return false;
        }

        FactionHQ? hq = CommanderGameAccess.GetLocalHq();
        CommanderState? state = CommanderStateService.LocalState;
        if (state != null && state.TryGetCarryForPayload(payload.persistentID.Id, out _))
        {
            return false;
        }

        var unitIds = new List<uint>();
        for (int i = 0; i < selectionService.SelectedUnits.Count; i++)
        {
            Unit unit = selectionService.SelectedUnits[i];
            if (unit == null || unit.disabled || !CommanderGameAccess.ShouldAllowCommanderMove(unit))
            {
                continue;
            }

            if (state != null && state.TryGetCarryForHauler(unit.persistentID.Id, out _))
            {
                continue;
            }

            if (!emplacement.CanQueueLoad(hq, unit, payload, out _))
            {
                continue;
            }

            uint unitId = unit.persistentID.Id;
            if (unitId != 0u && !unitIds.Contains(unitId))
            {
                unitIds.Add(unitId);
            }
        }

        if (unitIds.Count == 0)
        {
            return false;
        }

        GlobalPosition point = payload.transform.GlobalPosition();
        CommanderStateService.RequestQueueOrder(
            unitIds,
            CommanderOrderKind.Load,
            point,
            true,
            default,
            false,
            CommanderShortcutInput.IsPressed(CommanderSettings.AddToSelection),
            0f,
            payload.persistentID.Id);
        return true;
    }

    /// <summary>
    /// Right-click on the tactical map (M11-C, O10): the same move order the world click issues, from the point the
    /// map cursor projects to. Both points are the same because a map pixel carries no ground/water split.
    /// </summary>
    internal void TryIssueMapMoveOrder(GlobalPosition point)
    {
        if (selectionService.SelectedUnits.Count == 0)
        {
            return;
        }

        var unitIds = new List<uint>();
        for (int i = 0; i < selectionService.SelectedUnits.Count; i++)
        {
            Unit unit = selectionService.SelectedUnits[i];
            if (unit == null || unit.disabled || !CommanderGameAccess.ShouldAllowCommanderMove(unit))
            {
                continue;
            }

            uint unitId = unit.persistentID.Id;
            if (unitId != 0u && !unitIds.Contains(unitId))
            {
                unitIds.Add(unitId);
            }
        }

        if (unitIds.Count == 0)
        {
            return;
        }

        CommanderStateService.RequestQueueOrder(
            unitIds,
            CommanderOrderKind.Move,
            point,
            true,
            point,
            true,
            CommanderShortcutInput.IsPressed(CommanderSettings.AddToSelection));
    }

    /// <summary>
    /// Resolves the selection and a clicked point into one destination per unit: ships get the water point, ground
    /// vehicles the ground point, and both are spread into the configured formation. Shared by the queue service on
    /// the server, so a host and a client order the same way to the same places.
    /// </summary>
    internal static void ResolveMoveDestinations(
        FactionHQ? hq,
        IReadOnlyList<Unit> units,
        GlobalPosition groundDestination,
        bool hasGroundDestination,
        GlobalPosition waterDestination,
        bool hasWaterDestination,
        List<MoveTarget> into)
    {
        into.Clear();
        int commandableCount = 0;
        for (int i = 0; i < units.Count; i++)
        {
            if (CommanderGameAccess.ShouldAllowCommanderMove(units[i], hq))
            {
                commandableCount++;
            }
        }

        float spacing = CommanderSettings.MoveSpacing;
        int assignedIndex = 0;
        int groundSlot = 0;
        int shipSlot = 0;
        for (int i = 0; i < units.Count; i++)
        {
            Unit unit = units[i];
            if (!CommanderGameAccess.ShouldAllowCommanderMove(unit, hq))
            {
                continue;
            }

            GlobalPosition destination;
            if (unit is Ship)
            {
                if (!hasWaterDestination)
                {
                    continue;
                }

                destination = CommanderDestinationFormation.ApplyOffset(waterDestination, shipSlot++, ShipFormationSpacingMeters);
            }
            else
            {
                if (!hasGroundDestination)
                {
                    continue;
                }

                destination = CommanderDestinationFormation.ApplyOffset(groundDestination, groundSlot++, GroundFormationSpacingMeters);
            }

            if (commandableCount > 1)
            {
                destination = ApplyFormationOffset(destination, assignedIndex, commandableCount, spacing);
                assignedIndex++;
            }

            into.Add(new MoveTarget { Unit = unit, Destination = destination });
        }
    }

    private static GlobalPosition ApplyFormationOffset(GlobalPosition center, int index, int count, float spacing)
    {
        string formation = CommanderSettings.MoveFormation;
        if (formation == "Line")
        {
            float offset = (index - (count - 1) / 2f) * spacing;
            return new GlobalPosition(center.x + offset, center.y, center.z);
        }
        else if (formation == "Quadratic")
        {
            int cols = Mathf.CeilToInt(Mathf.Sqrt(count));
            int row = index / cols;
            int col = index % cols;
            float offsetX = (col - (cols - 1) / 2f) * spacing;
            int rowsTotal = Mathf.CeilToInt((float)count / cols);
            float offsetZ = (row - (rowsTotal - 1) / 2f) * spacing;
            return new GlobalPosition(center.x + offsetX, center.y, center.z + offsetZ);
        }
        else
        {
            // Circular (default)
            if (count == 1) return center;
            float angle = 2f * Mathf.PI * index / count;
            float radius = count * spacing / (2f * Mathf.PI);
            float offsetX = Mathf.Cos(angle) * radius;
            float offsetZ = Mathf.Sin(angle) * radius;
            return new GlobalPosition(center.x + offsetX, center.y, center.z + offsetZ);
        }
    }

    internal void Tick()
    {
        stoppedUnits.RemoveWhere(static unit => unit == null || unit.disabled);
        List<Unit>? staleDestinations = null;
        foreach (KeyValuePair<Unit, GlobalPosition> entry in playerDestinations)
        {
            if (entry.Key != null
                && !entry.Key.disabled
                && CommanderGameAccess.HorizontalDistance(entry.Key.transform.position, entry.Value.ToLocalPosition()) > 25f)
            {
                continue;
            }

            staleDestinations ??= new List<Unit>();
            staleDestinations.Add(entry.Key!);
        }
        if (staleDestinations != null)
        {
            for (int i = 0; i < staleDestinations.Count; i++)
            {
                playerDestinations.Remove(staleDestinations[i]);
            }
        }
        if (stoppedUnits.Count == 0)
        {
            return;
        }
        foreach (Unit unit in stoppedUnits)
        {
            if (unit.rb == null)
            {
                continue;
            }

            unit.rb.linearVelocity = Vector3.zero;
            unit.rb.angularVelocity = Vector3.zero;
        }
    }

    /// <summary>
    /// STOP (E, D40/U15): cancel the current order **and the whole queue** and stop in place without locking the
    /// unit down. The queue lives on the server, so the clear is an intent alongside the local stop.
    /// </summary>
    internal void StopSelectedUnits()
    {
        StopSelectedUnits(holdPosition: false, clearQueue: true);
    }

    /// <summary>
    /// HOLD: stay in place and engage only what comes into range. It sets a destination of its own, which drops the
    /// unit's queued orders the same way a STOP does - a plan behind a holding unit would be nonsense.
    /// </summary>
    internal void HoldSelectedUnits()
    {
        StopSelectedUnits(holdPosition: true, clearQueue: false);
    }

    private void StopSelectedUnits(bool holdPosition, bool clearQueue)
    {
        List<uint>? cleared = clearQueue ? new List<uint>() : null;
        for (int i = 0; i < selectionService.SelectedUnits.Count; i++)
        {
            Unit unit = selectionService.SelectedUnits[i];
            if (!CommanderGameAccess.ShouldAllowCommanderMove(unit))
            {
                continue;
            }

            CommanderGameAccess.SetUnitHoldPosition(unit, holdPosition);
            CommanderGameAccess.GetUnitCommand(unit)?.SetDestination(unit.transform.GlobalPosition(), false);
            stoppedUnits.Add(unit);
            playerDestinations.Remove(unit);
            if (cleared != null && unit.persistentID.Id != 0u)
            {
                cleared.Add(unit.persistentID.Id);
            }
        }

        if (cleared != null && cleared.Count > 0)
        {
            CommanderStateService.RequestClearOrders(cleared);
        }
    }

    internal void ResumeAiForSelectedUnits()
    {
        var cleared = new List<uint>();
        for (int i = 0; i < selectionService.SelectedUnits.Count; i++)
        {
            Unit unit = selectionService.SelectedUnits[i];
            if (!CommanderGameAccess.ShouldAllowCommanderMove(unit))
            {
                continue;
            }

            CommanderGameAccess.SetUnitHoldPosition(unit, false);
            stoppedUnits.Remove(unit);
            playerDestinations.Remove(unit);
            if (unit.persistentID.Id != 0u)
            {
                cleared.Add(unit.persistentID.Id);
            }
            if (TryReturnToBasegameLogistics(unit))
            {
                continue;
            }
            if (MissionPosition.TryGetClosestPosition(unit, out GlobalPosition destination))
            {
                CommanderGameAccess.GetUnitCommand(unit)?.SetDestination(destination, false);
            }
        }

        // Handing a unit back to the base game AI drops the Commander's queued orders for it (M11-A).
        if (cleared.Count > 0)
        {
            CommanderStateService.RequestClearOrders(cleared);
        }
    }

    private static bool TryReturnToBasegameLogistics(Unit unit)
    {
        if (!unit.TryGetComponent(out RearmVehicleAI rearmAi)
            || !unit.TryGetComponent(out Rearmer rearmer))
        {
            return false;
        }

        RearmMissionController? controller = unit.NetworkHQ?.RearmMissionController;
        if (controller != null)
        {
            for (int i = controller.Missions.Count - 1; i >= 0; i--)
            {
                RearmMissionController.RearmMission mission = controller.Missions[i];
                if (ReferenceEquals(mission.Rearmer, rearmer))
                {
                    mission.AssignRearmer(null);
                }
            }
        }

        rearmAi.AssignMission(null!);
        bool needsRestock = rearmer.GetMaxCapacity() > 0f
            && rearmer.Capacity < rearmer.GetMaxCapacity() * 0.5f;
        MethodInfo? stateMethod = needsRestock ? RearmVehicleRestockMethod : RearmVehicleWaitMethod;
        try
        {
            stateMethod?.Invoke(rearmAi, null);
        }
        catch (System.Exception exception)
        {
            CommanderPlugin.Log.LogWarning($"Failed to return {unit.unitName} to Basegame rearm AI: {exception.Message}");
            if (unit is GroundVehicle vehicle)
            {
                vehicle.StopImmediately();
            }
            rearmer.AvailableForMission = !needsRestock;
        }
        return true;
    }

    internal bool TryGetPlayerDestination(Unit unit, out GlobalPosition destination)
    {
        return playerDestinations.TryGetValue(unit, out destination);
    }

    internal static void NotifyPlayerDestination(UnitCommand command, GlobalPosition destination, Player? player)
    {
        if (player == null || Instance == null)
        {
            return;
        }

        Unit? unit = command.GetComponent<Unit>();
        if (unit == null || !CommanderGameAccess.ShouldAllowCommanderMove(unit))
        {
            return;
        }

        Instance.stoppedUnits.Remove(unit);
        Instance.playerDestinations[unit] = destination;
    }
}
