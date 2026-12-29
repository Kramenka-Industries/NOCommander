using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Commander artillery ownership (M11-J, O7) and the FIRE POS barrage (M11-K, O3).
///
/// <para>The spike answered both owner reports at once. A mobile artillery piece carries the base game's
/// <c>MobileArtilleryAI</c>: on the server its <c>OnInitialize</c> stows the turrets and starts a state machine
/// that drives the vehicle toward the nearest objective or tracked enemy and, in its Attack state, unstows the
/// turrets and stops the vehicle. The firing is not the AI at all: once the turrets are unstowed the turret's own
/// target search (<c>Turret.ChooseTarget</c>, fed by <c>FireSupportTargetSearch</c>, <c>DatalinkTargetSearch</c> or
/// the unit's target detectors) picks whatever the faction tracks inside its firing cone, and
/// <c>Turret.FixedUpdate</c> fires at it. Manual aiming cannot be the barrage: <c>Turret.FixedUpdate</c> aims
/// along <c>manualVector</c> and returns before the firing check whenever <c>manual</c> is set, and the target
/// search routines bail out in manual mode too. So FIRE POS has to be a <b>station target</b>.</para>
///
/// <para>Rules for a <b>Commander-owned</b> artillery piece: the base game's AI is parked (see
/// <see cref="Park"/>), the turrets are never left stowed so the piece can fire at all, the turret's autonomous
/// target search may only pick a target while the unit is under a player's attack order (ATTACK, FAST ATTACK or an
/// attack on a named unit), and a FIRE POS head order that the unit has reached assigns the nearest enemy the
/// faction has <em>observed</em> inside the circle as the station target itself. Unowned base-game artillery is
/// never touched: every entry point checks the server-side ownership registry first.</para>
///
/// <para>Server only, like the order queue that drives it.</para>
/// </summary>
internal static class CommanderArtilleryService
{
    /// <summary>How often the ownership and fire-control pass runs; the turret itself aims every physics step.</summary>
    private const float TickIntervalSeconds = 0.25f;

    /// <summary>
    /// The <c>MobileArtilleryAI.AIState</c> value that parks the state machine: every loop in the component waits
    /// for <c>currentState == &lt;its own state&gt;</c> and no state has this number, so all of them end.
    /// </summary>
    private const int ParkedStateNumber = 99;

    private static readonly FieldInfo? CurrentStateField = AccessTools.Field(typeof(MobileArtilleryAI), "currentState");
    private static readonly List<uint> ownedScratch = new();

    /// <summary>Unit id to the target unit id the mod pushed for its FIRE POS area, so it is only re-sent on change.</summary>
    private static readonly Dictionary<uint, uint> areaTargets = new();

    private static readonly PersistentID[] noTargets = Array.Empty<PersistentID>();

    private static object? parkedState;
    private static float nextTickAt;

    /// <summary>
    /// The <c>MobileArtilleryAI_OnInitialize</c> prefix (true = let the base game run it). A freshly spawned unit is
    /// usually not registered yet when the game invokes this, so <see cref="Tick"/> parks an AI that already started
    /// as well; this is the fast path for a unit whose ownership is already known.
    /// </summary>
    internal static bool ShouldRunAi(MobileArtilleryAI? ai)
    {
        GroundVehicle? vehicle = ai != null ? ai.GetComponentInParent<GroundVehicle>() : null;
        if (!IsCommanderOwned(vehicle))
        {
            return true;
        }

        // The base game stows the turrets first thing in that method; a stowed turret never fires, so an owned
        // piece keeps them deployed instead (the risk O7 names).
        vehicle!.StowTurrets(false);
        return false;
    }

    /// <summary>
    /// The <c>Turret.ChooseTarget</c> prefix (true = let the base game pick a target). For a Commander-owned
    /// artillery piece the target search only runs while the unit is under an attack order; without one the piece
    /// holds its fire. FIRE POS is not one of those orders: it assigns its own area target (M11-K).
    /// </summary>
    internal static bool AllowsTargetAcquisition(Unit? unit)
    {
        if (!IsCommanderOwned(unit) || FindAi(unit) == null)
        {
            return true;
        }

        return CommanderOrderQueueService.HasEngageOrder(unit!.persistentID.Id);
    }

    internal static void ResetSession()
    {
        ownedScratch.Clear();
        areaTargets.Clear();
        parkedState = null;
        nextTickAt = 0f;
    }

    /// <summary>Server tick: parks every owned artillery piece's base-game AI and runs the mod's fire control.</summary>
    internal static void Tick()
    {
        if (Time.unscaledTime < nextTickAt)
        {
            return;
        }

        nextTickAt = Time.unscaledTime + TickIntervalSeconds;

        ownedScratch.Clear();
        CommanderOwnershipService.CopyOwnedUnitIds(ownedScratch);

        for (int i = 0; i < ownedScratch.Count; i++)
        {
            uint unitId = ownedScratch[i];
            if (!new PersistentID { Id = unitId }.TryGetUnit(out Unit unit) || unit == null || unit.disabled)
            {
                areaTargets.Remove(unitId);
                continue;
            }

            MobileArtilleryAI? ai = FindAi(unit);
            if (ai == null)
            {
                areaTargets.Remove(unitId);
                continue;
            }

            Park(ai, unit);
            UpdateFireControl(unit, unitId);
        }
    }

    /// <summary>
    /// Stops the base-game artillery AI on a Commander-owned piece: its state machine is parked on a state no loop
    /// matches, the turrets are kept unstowed (the invariant the piece needs to fire at all) and a unit without a
    /// player order holds its position. Repeated every tick on purpose - a state machine that re-enters a state in
    /// the meantime (Reload hands over to Attack) is parked again before it can drive the unit.
    /// </summary>
    private static void Park(MobileArtilleryAI ai, Unit unit)
    {
        if (CurrentStateField != null && ParkedStateValue() is object parked)
        {
            CurrentStateField.SetValue(ai, parked);
        }

        if (unit is GroundVehicle vehicle)
        {
            // SetStowed returns immediately when the turret is already deployed, so this is a cheap invariant check.
            vehicle.StowTurrets(false);
            if (!vehicle.GetHoldPosition() && !CommanderOrderQueueService.HasOrders(unit.persistentID.Id))
            {
                CommanderGameAccess.SetUnitHoldPosition(unit, true);
            }
        }
    }

    /// <summary>
    /// One pass of the mod's own fire control for one parked piece: a FIRE POS head order the unit has reached gets
    /// the nearest observed enemy inside its circle pushed onto the weapon stations, an attack order leaves the
    /// station targets to the base game's own target search, and anything else clears them so the piece holds fire.
    /// </summary>
    private static void UpdateFireControl(Unit unit, uint unitId)
    {
        bool firePos = CommanderOrderQueueService.TryGetHeadOrder(unitId, out CommanderOrderQueueService.QueuedWaypoint head)
            && head.Kind == (byte)CommanderOrderKind.FirePos
            && CommanderGameAccess.HorizontalDistance(unit.transform.position, head.Position.ToLocalPosition()) <= head.Radius;

        if (firePos)
        {
            Unit? target = FindAreaTarget(unit, head.Position, head.Radius);
            if (target != null)
            {
                if (!areaTargets.TryGetValue(unitId, out uint assigned) || assigned != target.persistentID.Id)
                {
                    areaTargets[unitId] = target.persistentID.Id;
                    SetStationTarget(unit, target);
                }

                return;
            }
        }
        else if (CommanderOrderQueueService.HasEngageOrder(unitId))
        {
            // ATTACK, FAST ATTACK or an attack on a named unit: the base game's target search is allowed and owns
            // the station targets (<see cref="AllowsTargetAcquisition"/>).
            areaTargets.Remove(unitId);
            return;
        }

        // No order that may fire, or a FIRE POS area with nothing observed inside it: hold fire.
        areaTargets.Remove(unitId);
        ClearStationTargets(unit);
    }

    /// <summary>
    /// The FIRE POS barrage target (M11-K): the nearest hostile unit the faction's tracking database has
    /// <b>observed</b> inside the circle and within the piece's own gun range. The area chooses which target and
    /// where the piece parks; the turret's own aim solver still has to be able to lay the gun on it.
    /// </summary>
    private static Unit? FindAreaTarget(Unit unit, GlobalPosition center, float radius)
    {
        if (!CommanderOwnershipService.TryGetOwner(unit.persistentID.Id, out FactionHQ hq))
        {
            return null;
        }

        float maxRange = GetMaxRange(unit);
        if (maxRange <= 0f)
        {
            return null;
        }

        Vector3 centerLocal = center.ToLocalPosition();
        Unit? best = null;
        float bestDistance = float.MaxValue;

        foreach (KeyValuePair<PersistentID, TrackingInfo> pair in hq.trackingDatabase)
        {
            TrackingInfo info = pair.Value;
            if (info == null || !info.Observed() || !info.TryGetUnit(out Unit candidate) || candidate == null || candidate.disabled)
            {
                continue;
            }

            if (candidate.NetworkHQ == null || candidate.NetworkHQ == hq)
            {
                continue;
            }

            Vector3 position = candidate.transform.position;
            if (CommanderGameAccess.HorizontalDistance(position, centerLocal) > radius)
            {
                continue;
            }

            float distance = CommanderGameAccess.HorizontalDistance(position, unit.transform.position);
            if (distance > maxRange || distance >= bestDistance)
            {
                continue;
            }

            best = candidate;
            bestDistance = distance;
        }

        return best;
    }

    /// <summary>The piece's own maximum range, read from its weapon data (0 when the unit has no weapon station).</summary>
    private static float GetMaxRange(Unit unit)
    {
        List<WeaponStation>? stations = unit.weaponStations;
        if (stations == null || stations.Count == 0 || stations[0] == null || stations[0].WeaponInfo == null)
        {
            return 0f;
        }

        return stations[0].WeaponInfo.targetRequirements.maxRange;
    }

    /// <summary>Pushes one target onto every weapon station of the unit (the mod's FIRE POS barrage target).</summary>
    private static void SetStationTarget(Unit unit, Unit target)
    {
        List<WeaponStation>? stations = unit.weaponStations;
        if (stations == null || stations.Count == 0)
        {
            return;
        }

        PersistentID[] ids = { target.persistentID };
        for (int i = 0; i < stations.Count; i++)
        {
            WeaponStation? station = stations[i];
            if (station != null)
            {
                ApplyStationTargets(unit, station, ids);
            }
        }

        CommanderPlugin.Log.LogInfo(
            $"Commander artillery: {CommanderGameAccess.GetUnitLabel(unit)} shells {CommanderGameAccess.GetUnitLabel(target)} "
            + $"inside its FIRE POS area.");
    }

    /// <summary>Clears the station targets of a piece that may not fire right now (only touches stations in use).</summary>
    private static void ClearStationTargets(Unit unit)
    {
        List<WeaponStation>? stations = unit.weaponStations;
        if (stations == null)
        {
            return;
        }

        for (int i = 0; i < stations.Count; i++)
        {
            WeaponStation? station = stations[i];
            if (station == null || station.GetStationTarget() == null)
            {
                continue;
            }

            ApplyStationTargets(unit, station, noTargets);
        }
    }

    /// <summary>
    /// Writes one station target: applied locally (the server is the peer that fires) and announced through the
    /// game's own <c>Unit.RpcSetStationTargets</c>, which is the call <c>Turret.ChooseTarget</c> broadcasts when the
    /// base game picks a target itself, so every client draws the same turret state. An empty span clears it.
    /// </summary>
    private static void ApplyStationTargets(Unit unit, WeaponStation station, ReadOnlySpan<PersistentID> ids)
    {
        station.SetStationTargets(ids);
        if (unit.IsServer)
        {
            unit.RpcSetStationTargets(station.Number, ids);
        }
    }

    private static MobileArtilleryAI? FindAi(Unit? unit)
    {
        return unit is GroundVehicle vehicle ? vehicle.GetComponentInChildren<MobileArtilleryAI>(true) : null;
    }

    /// <summary>
    /// True when the server-side ownership registry knows the unit as the Commander's. The registry is the
    /// authority for this rule: a client's synced copy is not needed because the base game's artillery AI only runs
    /// on the server.
    /// </summary>
    private static bool IsCommanderOwned(Unit? unit)
    {
        return unit != null && !unit.disabled && unit.persistentID.Id != 0u
            && CommanderOwnershipService.TryGetOwner(unit.persistentID.Id, out _);
    }

    /// <summary>The boxed parked state, created once: <c>AIState</c> is a private nested enum of the game class.</summary>
    private static object? ParkedStateValue()
    {
        if (parkedState == null && CurrentStateField != null)
        {
            parkedState = Enum.ToObject(CurrentStateField.FieldType, ParkedStateNumber);
        }

        return parkedState;
    }
}
