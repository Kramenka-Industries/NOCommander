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

    /// <summary>
    /// Steepest elevation a Commander artillery piece is allowed to use for lobbed fire. The base game's turret
    /// clamps its barrel to the prefab's own <c>maxElevation</c>; a piece whose limit is flatter than this is raised
    /// to it so an indirect shot is possible at all (owner report, M11-M). The base game's own high-trajectory
    /// branch goes up to a near-vertical 90 degrees, so the ceiling sits just below it (M11-T, owner report: an
    /// ATTACK shot must go over buildings and obstacles too, and a close target needs a steep arc to be reachable
    /// at all - at 85 degrees a target closer than roughly 1.5 km had no lob and fell back to the flat shot).
    /// </summary>
    private const float HighAngleCeilingDegrees = 89f;

    /// <summary>
    /// The lowest elevation that counts as a lobbed shot: from 45 degrees the shell climbs clear of the terrain in
    /// front of the gun, which is what the owner asked for. A flatter high arc cannot clear a hill and is left to
    /// the base game's own aim.
    /// </summary>
    private const float MinimumHighAngleDegrees = 45f;

    /// <summary>Coarse elevation grid of the lob search (degrees); the best cell is then refined by golden section.</summary>
    private const float LobSearchStepDegrees = 6f;

    /// <summary>Smallest predicted miss (metres) that still counts as a hit; a big target widens it to its own radius.</summary>
    private const float LobMinimumHitRadiusMeters = 12f;

    /// <summary>
    /// How far the target may move before the solved arc is recomputed, and the longest a solution is reused. A
    /// solve runs the base game's own trajectory simulation a dozen times, so the result is cached: the turret asks
    /// for the aim vector every physics step, but a target creeping a few metres does not change the arc.
    /// </summary>
    private const float LobRecomputeDistanceMeters = 25f;
    private const float LobRecomputeSeconds = 2f;

    /// <summary>Initial time step of the trajectory simulation; the game's own solver starts at 0.1 s.</summary>
    private const float LobSimulationTimeStep = 0.2f;

    private static readonly FieldInfo? TurretAimSolverField = AccessTools.Field(typeof(Turret), "aimSolver");
    private static readonly FieldInfo? TurretMaxElevationField = AccessTools.Field(typeof(Turret), "maxElevation");
    private static readonly FieldInfo? AimAttachedUnitField = AccessTools.Field(typeof(AimSolver), "attachedUnit");
    private static readonly FieldInfo? AimCurrentTargetField = AccessTools.Field(typeof(AimSolver), "currentTarget");
    private static readonly FieldInfo? AimWeaponInfoField = AccessTools.Field(typeof(AimSolver), "weaponInfo");
    private static readonly FieldInfo? AimFiringTransformField = AccessTools.Field(typeof(AimSolver), "firingTransform");
    private static readonly FieldInfo? AimArtilleryDragField = AccessTools.Field(typeof(AimSolver), "artilleryDragCoef");
    private static readonly FieldInfo? TurretFiringConesField = AccessTools.Field(typeof(Turret), "firingCones");
    private static readonly FieldInfo? ConeAngleField = AccessTools.Field(typeof(FiringCone), "coneAngle");
    private static readonly FieldInfo? ConeExclusionField = AccessTools.Field(typeof(FiringCone), "exclusion");

    /// <summary>Unit id to the last high-angle shot logged for it, so the diagnostic line is not a per-tick flood.</summary>
    private static readonly Dictionary<uint, uint> loggedHighAngleTargets = new();

    /// <summary>Unit id to the cached lob arc of its current target (M11-T): one solve per target and range band.</summary>
    private static readonly Dictionary<uint, LobSolution> lobSolutions = new();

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
        loggedHighAngleTargets.Clear();
        lobSolutions.Clear();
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
                lobSolutions.Remove(unitId);
                continue;
            }

            MobileArtilleryAI? ai = FindAi(unit);
            if (ai == null)
            {
                areaTargets.Remove(unitId);
                lobSolutions.Remove(unitId);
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

            EnsureIndirectFireCapability(vehicle);
        }
    }

    /// <summary>
    /// Makes the piece able to take the steep arcs the lobbed aim asks for (owner reports M11-M and M11-T). Two
    /// prefab limits stand in the way and both are only ever widened, never tightened, and only on a Commander-owned
    /// artillery piece:
    /// <list type="bullet">
    /// <item><c>Turret.maxElevation</c> - the base game clamps the barrel to it, and an indirect shot needs 45
    /// degrees or more;</item>
    /// <item>the turret's firing cones - <c>Turret.AimTurret</c> clamps an aim vector that leaves the cone back to
    /// the cone edge, and the turret only fires once it is within a degree of the aim vector, so a cone built for
    /// flat fire silently turns a lob back into a flat shot. Exclusion cones (no-fire zones) are left alone.</item>
    /// </list>
    /// </summary>
    private static void EnsureIndirectFireCapability(GroundVehicle vehicle)
    {
        if (vehicle.weaponStations == null)
        {
            return;
        }

        foreach (WeaponStation station in vehicle.weaponStations)
        {
            if (station?.Turrets == null)
            {
                continue;
            }

            foreach (Turret turret in station.Turrets)
            {
                if (turret == null)
                {
                    continue;
                }

                if (TurretMaxElevationField?.GetValue(turret) is float limit && limit < HighAngleCeilingDegrees)
                {
                    TurretMaxElevationField.SetValue(turret, HighAngleCeilingDegrees);
                }

                WidenFiringCones(turret);
            }
        }
    }

    /// <summary>Widens every firing cone that is not an exclusion cone to the steepest lob elevation.</summary>
    private static void WidenFiringCones(Turret turret)
    {
        if (TurretFiringConesField?.GetValue(turret) is not FiringCone[] cones)
        {
            return;
        }

        for (int i = 0; i < cones.Length; i++)
        {
            FiringCone? cone = cones[i];
            if (cone == null || ConeExclusionField?.GetValue(cone) is true)
            {
                continue;
            }

            if (ConeAngleField?.GetValue(cone) is float angle && angle < HighAngleCeilingDegrees)
            {
                ConeAngleField.SetValue(cone, HighAngleCeilingDegrees);
            }
        }
    }

    /// <summary>
    /// The high-angle (lobbed) aim of a Commander artillery turret (M11-M, owner report: "artillery fire position
    /// tries to resolve a direct line of fire, make artillery try to shoot high over terrain if possible"; M11-T,
    /// owner report: an ATTACK order "still shoots low", slamming rounds into buildings and obstacles instead of
    /// over them). The base game's <c>AimSolver.GetAimVector</c> shoots flat unless the prefab's artillery flag and
    /// the alternating high-trajectory switch line up, and the firing check refuses to shoot while terrain blocks
    /// the line of fire, so an artillery piece behind a hill never fired. This hands the turret a steep ballistic
    /// arc instead: the launch elevation in [45 degrees, the turret's ceiling] that actually lands on the target
    /// when it is flown through the base game's own <see cref="Kinematics.TrajectorySim"/> (the same muzzle speed,
    /// drag and gravity the shell obeys), found by a coarse grid over the elevation and a golden-section refine,
    /// with the base game's analytic high root as the fallback when the simulation cannot be run. Everything else -
    /// slewing, lock time, the firing check, the replicated shot - stays the base game's own
    /// <c>Turret.FixedUpdate</c>.
    /// </summary>
    internal static bool TryGetHighAngleAim(AimSolver? solver, out Vector3 direction, out float targetRange)
    {
        direction = default;
        targetRange = 0f;
        if (solver == null || !CommanderOwnershipService.HasAny)
        {
            // Cheap gate: this prefix runs for every turret in the mission on every physics step, so with no
            // Commander unit alive at all there is nothing to look for.
            return false;
        }

        Unit? unit = AimAttachedUnitField?.GetValue(solver) as Unit;
        Unit? target = AimCurrentTargetField?.GetValue(solver) as Unit;
        WeaponInfo? info = AimWeaponInfoField?.GetValue(solver) as WeaponInfo;
        Transform? firing = AimFiringTransformField?.GetValue(solver) as Transform;
        if (unit == null || unit.disabled || target == null || target.disabled || info == null || firing == null)
        {
            return false;
        }

        // Commander artillery only, and only while that piece may fire at this target: the mod's own FIRE POS area
        // target (M11-K) or an engage order (M11-J, including the hold at the end of an arrived ATTACK, M11-T).
        // Note this is NOT the base game's acquisition gate - that one is deliberately blocked for FIRE POS, which
        // is exactly the order that needs the lobbed shot.
        uint unitId = unit.persistentID.Id;
        if (!IsCommanderOwned(unit) || FindAi(unit) == null)
        {
            return false;
        }

        bool areaTarget = areaTargets.TryGetValue(unitId, out uint areaTargetId)
            && areaTargetId == target.persistentID.Id;
        if (!areaTarget && !CommanderOrderQueueService.HasEngageOrder(unitId))
        {
            return false;
        }

        if (unit.NetworkHQ == null || !unit.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition known))
        {
            return false;
        }

        Vector3 toTarget = known.ToLocalPosition() - firing.position;
        Vector3 horizontal = new(toTarget.x, 0f, toTarget.z);
        float range = horizontal.magnitude;
        if (range < 1f)
        {
            return false;
        }

        TargetRequirements requirements = info.targetRequirements;
        if (requirements.maxRange > 0f && range > requirements.maxRange)
        {
            return false;
        }

        if (requirements.minRange > 0f && range < requirements.minRange)
        {
            return false;
        }

        if (info.muzzleVelocity <= 0f)
        {
            return false;
        }

        Turret? turret = FindTurret(solver, unit);
        float ceiling = Mathf.Clamp(
            turret != null && TurretMaxElevationField?.GetValue(turret) is float limit && limit > 0f
                ? limit
                : HighAngleCeilingDegrees,
            MinimumHighAngleDegrees,
            HighAngleCeilingDegrees);
        if (ceiling <= MinimumHighAngleDegrees)
        {
            return false;
        }

        float hitRadius = Mathf.Max(LobMinimumHitRadiusMeters, target.maxRadius);
        if (!TrySolveLob(solver, unitId, target, info, firing.GlobalPosition(), known, horizontal, range, ceiling, hitRadius, out float angleDegrees))
        {
            return false;
        }

        if (angleDegrees < MinimumHighAngleDegrees || angleDegrees > ceiling)
        {
            return false;
        }

        direction = horizontal.normalized + Vector3.up * Mathf.Tan(angleDegrees * Mathf.Deg2Rad);
        targetRange = FastMath.Distance(known, firing.GlobalPosition());
        LogHighAngle(unit, target, turret, angleDegrees, ceiling);
        return true;
    }

    /// <summary>One solved lob: which target it was for, at what range, at which elevation, and when it was solved.</summary>
    private struct LobSolution
    {
        internal uint TargetId;
        internal float Range;
        internal float Angle;
        internal float SolvedAt;
        internal bool Valid;
    }

    /// <summary>
    /// The lob elevation for this piece and target, cached: the turret asks for the aim vector every physics step
    /// and a solve runs the trajectory simulation a dozen times, so the arc is only recomputed when the target
    /// changes, it moves more than <see cref="LobRecomputeDistanceMeters"/>, or the solution is older than
    /// <see cref="LobRecomputeSeconds"/>. A failed solve is cached as well (short-lived) so an unreachable target is
    /// not re-searched every step.
    /// </summary>
    private static bool TrySolveLob(
        AimSolver solver,
        uint unitId,
        Unit target,
        WeaponInfo info,
        GlobalPosition muzzle,
        GlobalPosition known,
        Vector3 horizontal,
        float range,
        float ceiling,
        float hitRadius,
        out float angleDegrees)
    {
        uint targetId = target.persistentID.Id;
        float now = Time.unscaledTime;
        if (lobSolutions.TryGetValue(unitId, out LobSolution cached)
            && cached.TargetId == targetId
            && Mathf.Abs(cached.Range - range) <= LobRecomputeDistanceMeters
            && now - cached.SolvedAt <= LobRecomputeSeconds)
        {
            angleDegrees = cached.Angle;
            return cached.Valid;
        }

        bool solved = TrySearchLob(info, muzzle, known, horizontal, ceiling, hitRadius, out angleDegrees, out bool simulated);
        if (!solved && !simulated)
        {
            // Fallback: the base game's own artillery ballistics (AimSolver.GetAimVector, artillery branch), the
            // high root of the ballistic equation. Only used when the trajectory simulation could not answer at
            // all - when it did answer and no arc lands on the target, there is no lob to take.
            solved = TryAnalyticLob(solver, info, horizontal, range, ceiling, out angleDegrees);
        }

        lobSolutions[unitId] = new LobSolution
        {
            TargetId = targetId,
            Range = range,
            Angle = solved ? angleDegrees : 0f,
            SolvedAt = now,
            Valid = solved,
        };
        return solved;
    }

    /// <summary>
    /// Searches the launch elevation in [45 degrees, ceiling] for the arc that lands on the target, using the base
    /// game's own trajectory simulation (<see cref="Kinematics.TrajectorySim"/>): a coarse grid first, then a
    /// golden-section refine around the best cell. The elevation range above 45 degrees holds at most one solution
    /// for a given range (the range falls monotonically from its maximum near 45 degrees to zero at vertical), so
    /// the minimum predicted miss is the answer.
    /// </summary>
    private static bool TrySearchLob(
        WeaponInfo info,
        GlobalPosition muzzle,
        GlobalPosition known,
        Vector3 horizontal,
        float ceiling,
        float hitRadius,
        out float angleDegrees,
        out bool simulated)
    {
        angleDegrees = 0f;
        simulated = false;
        Vector3 flat = horizontal.normalized;

        float bestAngle = 0f;
        float bestMiss = float.MaxValue;
        for (float angle = MinimumHighAngleDegrees; angle <= ceiling + 0.01f; angle += LobSearchStepDegrees)
        {
            float candidate = Mathf.Min(angle, ceiling);
            float miss = SimulateMiss(info, muzzle, flat, candidate, known);
            if (miss < bestMiss)
            {
                bestMiss = miss;
                bestAngle = candidate;
            }
        }

        if (bestMiss >= float.MaxValue)
        {
            // The simulation could not be run at all: let the caller fall back to the analytic arc.
            return false;
        }

        simulated = true;

        float left = Mathf.Max(MinimumHighAngleDegrees, bestAngle - LobSearchStepDegrees);
        float right = Mathf.Min(ceiling, bestAngle + LobSearchStepDegrees);
        for (int i = 0; i < 6 && right - left > 0.2f; i++)
        {
            float first = left + (right - left) * 0.381966f;
            float second = right - (right - left) * 0.381966f;
            float firstMiss = SimulateMiss(info, muzzle, flat, first, known);
            float secondMiss = SimulateMiss(info, muzzle, flat, second, known);
            if (firstMiss < bestMiss)
            {
                bestMiss = firstMiss;
                bestAngle = first;
            }

            if (secondMiss < bestMiss)
            {
                bestMiss = secondMiss;
                bestAngle = second;
            }

            if (firstMiss <= secondMiss)
            {
                right = second;
            }
            else
            {
                left = first;
            }
        }

        if (bestMiss > hitRadius)
        {
            return false;
        }

        angleDegrees = bestAngle;
        return true;
    }

    /// <summary>
    /// How far the shell launched at <paramref name="angleDegrees"/> would miss the target, from the base game's
    /// trajectory simulation. <see cref="float.MaxValue"/> when the simulation cannot be used.
    /// </summary>
    private static float SimulateMiss(
        WeaponInfo info,
        GlobalPosition muzzle,
        Vector3 flatDirection,
        float angleDegrees,
        GlobalPosition targetPosition)
    {
        float radians = angleDegrees * Mathf.Deg2Rad;
        Vector3 launch = (flatDirection + Vector3.up * Mathf.Tan(radians)).normalized * info.muzzleVelocity;
        try
        {
            Kinematics.TrajectorySim(
                false,
                info,
                launch,
                muzzle,
                targetPosition,
                Vector3.zero,
                Vector3.zero,
                LobSimulationTimeStep,
                out Vector3 miss,
                out _);
            return miss.magnitude;
        }
        catch (System.Exception exception)
        {
            CommanderPlugin.Log.LogWarning($"Commander artillery: lob simulation failed: {exception.Message}");
            return float.MaxValue;
        }
    }

    /// <summary>
    /// The base game's analytic artillery ballistics (its <c>GetAimVector</c> artillery branch): the effective
    /// range grows with the drag coefficient and the fraction of maximum range the target sits at, and the high
    /// root of the ballistic equation is 90 degrees minus the low one. Used as the fallback when the trajectory
    /// simulation is unavailable.
    /// </summary>
    private static bool TryAnalyticLob(
        AimSolver solver,
        WeaponInfo info,
        Vector3 horizontal,
        float range,
        float ceiling,
        out float angleDegrees)
    {
        angleDegrees = 0f;
        float speed = info.muzzleVelocity > 0f ? info.muzzleVelocity : info.GetMaxSpeed();
        if (speed <= 0f)
        {
            return false;
        }

        float gravity = 9.81f * Mathf.Max(0.01f, info.gravMult);
        float drag = AimArtilleryDragField?.GetValue(solver) is float coefficient && coefficient > 0f ? coefficient : 1f;
        float ratio = info.targetRequirements.maxRange > 0f
            ? Mathf.Clamp01(range / info.targetRequirements.maxRange)
            : 0f;
        float effective = ratio > 0.2f
            ? Mathf.Lerp(range * (1f + 0.5f * drag), range * (1f + 1.5f * drag), ratio)
            : range;
        float sine = effective * gravity / (speed * speed);
        if (sine >= 1f)
        {
            return false;
        }

        float highAngleDegrees = (Mathf.PI * 0.5f - 0.5f * Mathf.Asin(sine)) * Mathf.Rad2Deg;
        if (highAngleDegrees < MinimumHighAngleDegrees || highAngleDegrees > ceiling)
        {
            return false;
        }

        angleDegrees = highAngleDegrees;
        return true;
    }

    /// <summary>The turret that owns an <see cref="AimSolver"/> instance (the solver is a field of the turret).</summary>
    private static Turret? FindTurret(AimSolver solver, Unit unit)
    {
        if (TurretAimSolverField == null)
        {
            return null;
        }

        List<WeaponStation>? stations = unit.weaponStations;
        if (stations == null)
        {
            return null;
        }

        for (int i = 0; i < stations.Count; i++)
        {
            List<Turret>? turrets = stations[i]?.Turrets;
            if (turrets == null)
            {
                continue;
            }

            for (int j = 0; j < turrets.Count; j++)
            {
                Turret? turret = turrets[j];
                if (turret != null && ReferenceEquals(TurretAimSolverField.GetValue(turret), solver))
                {
                    return turret;
                }
            }
        }

        return null;
    }

    /// <summary>One line per piece/target pair: which arc the lobbing aim is using and the turret's ceiling.</summary>
    private static void LogHighAngle(Unit unit, Unit target, Turret? turret, float angleDegrees, float ceiling)
    {
        uint unitId = unit.persistentID.Id;
        if (loggedHighAngleTargets.TryGetValue(unitId, out uint logged) && logged == target.persistentID.Id)
        {
            return;
        }

        loggedHighAngleTargets[unitId] = target.persistentID.Id;
        CommanderPlugin.Log.LogInfo(
            $"Commander artillery: {CommanderGameAccess.GetUnitLabel(unit)} lobs at {CommanderGameAccess.GetUnitLabel(target)} "
            + $"at {angleDegrees:0} degrees (turret ceiling {ceiling:0} degrees, "
            + (turret != null ? "high-angle aim" : "no turret found") + ").");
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
        lobSolutions.Remove(unitId);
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
