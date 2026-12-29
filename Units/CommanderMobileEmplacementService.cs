using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;

namespace NuclearOptionCommander;

internal sealed class CommanderMobileEmplacementService
{
    private const float TractorRange = 300f;
    private const float ArrivalDistance = 12f;
    private const float StagingDistance = 18f;
    private const float HandlingSeconds = 10f;
    private const float UpdateIntervalSeconds = 0.5f;
    private const float StatusDurationSeconds = 5f;

    /// <summary>
    /// How long a carry may run before it is given up and the payload is set down where the hauler is (M15 revision):
    /// a hauler that can never reach its destination must not trap the payload inside the job forever.
    /// </summary>
    private const float CarryTimeoutSeconds = 240f;

    private readonly CommanderSelectionService selectionService;
    private readonly List<RelocationJob> jobs = new();
    private readonly HashSet<GroundVehicle> reservedHaulers = new();

    private PendingRelocation? pendingRelocation;

    /// <summary>True once the right button was pressed after the relocation pick began (M12-A: right click confirms).</summary>
    private bool destinationArmed;
    private float nextUpdateAt;
    private float statusUntil;
    private string statusText = string.Empty;
    private GroundVehicle? availabilityTrailer;
    private bool cachedHaulerAvailable;
    private float nextAvailabilityCheckAt;

    private bool issuingInternalHaulerCommand;

    internal static CommanderMobileEmplacementService? Instance { get; private set; }

    internal CommanderMobileEmplacementService(CommanderSelectionService selectionService)
    {
        this.selectionService = selectionService;
        Instance = this;
    }

    internal bool AwaitingDestination => pendingRelocation != null;

    /// <summary>True once a fresh right press happened while awaiting the destination (the confirming click).</summary>
    internal bool DestinationArmed => destinationArmed;

    /// <summary>
    /// Per-frame while a destination is being picked (M12-A): arms the confirm on a fresh right press, and the ESC /
    /// Cancel binding drops the pick. Called by the input controller before it handles anything else.
    /// </summary>
    internal void TickDestinationPick()
    {
        if (pendingRelocation == null)
        {
            destinationArmed = false;
            return;
        }

        if (CommanderShortcutInput.IsDown(CommanderSettings.SecondaryAction))
        {
            destinationArmed = true;
        }
    }
    internal string StatusText => Time.unscaledTime <= statusUntil ? statusText : string.Empty;

    internal void Activate()
    {
        nextUpdateAt = CommanderScheduler.Stagger("mobile-emplacements", UpdateIntervalSeconds, 0.2f);
    }

    internal void Deactivate()
    {
        pendingRelocation = null;
        destinationArmed = false;
        statusText = string.Empty;
    }

    internal void ResetSession()
    {
        pendingRelocation = null;
        destinationArmed = false;
        jobs.Clear();
        reservedHaulers.Clear();
        statusText = string.Empty;
        availabilityTrailer = null;
        cachedHaulerAvailable = false;
        nextAvailabilityCheckAt = 0f;
        loggedRestoreFailures.Clear();
    }

    internal void TickActive()
    {
        if (AwaitingDestination && CommanderGameInput.CancelDown)
        {
            CancelRelocation();
        }
    }

    /// <summary>Drops a relocation pick that has not been placed yet (ESC / Cancel while awaiting the destination).</summary>
    internal void CancelRelocation()
    {
        if (pendingRelocation == null && !destinationArmed)
        {
            return;
        }

        pendingRelocation = null;
        destinationArmed = false;
        SetStatus("Payload relocation cancelled.");
    }

    internal void TickPersistent()
    {
        if (!CommanderScheduler.IsDue(ref nextUpdateAt, UpdateIntervalSeconds))
        {
            return;
        }

        for (int i = jobs.Count - 1; i >= 0; i--)
        {
            RelocationJob job = jobs[i];
            if (!UpdateJob(job))
            {
                continue;
            }

            if (job.Tractor != null && !job.Tractor.disabled)
            {
                CommanderGameAccess.SetUnitHoldPosition(job.Tractor, hold: false);
            }
            reservedHaulers.Remove(job.Tractor!);
            jobs.RemoveAt(i);
        }
    }

    /// <summary>
    /// True when this unit is a payload the towing system can move: a trailer-like or container-like unit per the
    /// editable class lists (M15, D53) - the old <c>manpower == 0</c> heuristic is no longer the authority.
    /// </summary>
    internal bool IsMoveablePayload(Unit? unit)
    {
        return unit is GroundVehicle vehicle
            && CommanderGameAccess.IsFriendlyUnit(vehicle, CommanderGameAccess.GetLocalHq())
            && CommanderUnitClassCatalog.IsPayload(vehicle.definition as VehicleDefinition);
    }

    internal bool IsMoveableTrailer(Unit? unit)
    {
        return IsMoveablePayload(unit);
    }

    /// <summary>The payload class of a selected unit: Trailer, Container or None (M15).</summary>
    internal static CommanderUnitClass PayloadClass(Unit? unit)
    {
        return unit is GroundVehicle vehicle
            ? CommanderUnitClassCatalog.Classify(vehicle.definition as VehicleDefinition)
            : CommanderUnitClass.None;
    }

    /// <summary>True when this unit is a hauler the towing system can drive: a tractor or a flatbed (M15).</summary>
    internal static bool IsHaulerUnit(Unit? unit)
    {
        return unit is GroundVehicle vehicle && CommanderUnitClassCatalog.IsHauler(vehicle.definition as VehicleDefinition);
    }

    /// <summary>The class of payload this hauler can carry: trailers for a tractor, containers for a flatbed.</summary>
    private static CommanderUnitClass HaulerPayloadClass(Unit hauler)
    {
        return hauler.definition is VehicleDefinition definition && CommanderUnitClassCatalog.IsFlatbed(definition)
            ? CommanderUnitClass.Container
            : CommanderUnitClass.Trailer;
    }

    /// <summary>
    /// True while this hauler holds a payload and waits for the player (the `Carried` stage the manual LOAD leaves
    /// it in): the UNLOAD cell shows then. While a job is driving a payload somewhere (a paired spawn, RELOCATE) the
    /// hauler is busy and the cell stays hidden (M15).
    /// </summary>
    internal bool IsCarrying(Unit? hauler)
    {
        return hauler is GroundVehicle vehicle && IsWaitingWithPayload(vehicle);
    }

    /// <summary>
    /// A player order was given to a hauler the towing service is driving (M15 revision, owner report: the tractor a
    /// paired spawn brought in could not be ordered anywhere): the haul is released and the payload, if it was being
    /// carried, is set down where the hauler stands. A hauler that merely waits with a payload (the manual LOAD's
    /// `Carried` stage) is already the player's to drive and keeps its payload. Returns true when a haul was
    /// released.
    /// </summary>
    internal bool ReleaseForPlayerOrder(uint unitId)
    {
        if (unitId == 0u)
        {
            return false;
        }

        for (int i = jobs.Count - 1; i >= 0; i--)
        {
            RelocationJob job = jobs[i];
            if (job.Tractor == null || job.Tractor.persistentID.Id != unitId)
            {
                continue;
            }

            if (job.Stage == RelocationStage.Carried)
            {
                // Loaded by hand and waiting for the player: the order just drives it, payload and all.
                return false;
            }

            if (job.TrailerRemoved)
            {
                RestoreTrailer(job, job.GetSafeRestorePosition());
            }

            if (job.Tractor != null && !job.Tractor.disabled)
            {
                CommanderGameAccess.SetUnitHoldPosition(job.Tractor, hold: false);
            }

            reservedHaulers.Remove(job.Tractor!);
            jobs.RemoveAt(i);
            SetStatus("The haul was cancelled; the payload was set down where the hauler stood.");
            return true;
        }

        return false;
    }

    /// <summary>True when a matching payload stands within the hauler's reach and can be loaded right now.</summary>
    internal bool HasMatchingPayloadInReach(Unit? hauler)
    {
        if (hauler is not GroundVehicle haulerVehicle || !IsHaulerUnit(haulerVehicle) || IsRelocating(haulerVehicle)
            || reservedHaulers.Contains(haulerVehicle))
        {
            return false;
        }

        return TryFindPayload(haulerVehicle, out _);
    }

    /// <summary>
    /// The manual LOAD half of the pair (M15, O48): the selected hauler picks up the nearest payload of its class
    /// within reach and waits with it - no destination, so it can then be driven anywhere with a normal move order
    /// and set down with UNLOAD.
    /// </summary>
    internal void BeginLoad()
    {
        if (NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active)
        {
            SetStatus("Towing is host-only.");
            return;
        }

        Unit? selected = selectionService.FocusedSelection;
        if (selected is not GroundVehicle hauler || !IsHaulerUnit(hauler))
        {
            SetStatus("Select a friendly tractor or flatbed first.");
            return;
        }

        if (IsRelocating(hauler))
        {
            SetStatus("This hauler already has a towing order.");
            return;
        }

        if (!TryFindPayload(hauler, out GroundVehicle payload))
        {
            SetStatus(CommanderUnitClassCatalog.HaulerFamilyName(HaulerPayloadClass(hauler)) == "Flatbed"
                ? "No container-like payload within 300 m for this flatbed."
                : "No trailer-like payload within 300 m for this tractor.");
            return;
        }

        var job = new RelocationJob(payload, hauler, null);
        jobs.Add(job);
        reservedHaulers.Add(hauler);
        CommanderGameAccess.SetUnitHoldPosition(hauler, hold: true);
        IssueHaulerDestination(hauler, job.PickupStagingPoint);
        SetStatus($"{CommanderGameAccess.GetUnitLabel(hauler)} is loading the {CommanderGameAccess.GetUnitLabel(payload)}.");
    }

    /// <summary>
    /// Server: puts a freshly spawned payload (trailer or container) straight onto its hauler and starts the carry
    /// to the destination - the payload is **towed / carried from the moment it exists** (owner report after the M15
    /// play-test: a payload spawned free on the apron is immobile and useless). The payload is captured and removed
    /// here (no 10 s load at the depot), the job starts in the transporting stage and the hauler drives off; the
    /// payload is restored at the destination by the normal unload step. Returns false when the pair could not be
    /// formed, so the caller leaves the payload where it is.
    /// </summary>
    internal bool StartLoadedCarryJob(GroundVehicle payload, GroundVehicle hauler, GlobalPosition destination)
    {
        if (payload == null || hauler == null || payload.disabled || hauler.disabled)
        {
            return false;
        }

        if (IsRelocating(payload) || IsRelocating(hauler))
        {
            return false;
        }

        var job = new RelocationJob(payload, hauler, destination);
        job.CaptureTrailerState();
        RemoveTransportedTrailer(job);
        job.Stage = RelocationStage.Transporting;
        job.StageStartedAt = Time.unscaledTime;
        jobs.Add(job);
        reservedHaulers.Add(hauler);
        CommanderGameAccess.SetUnitHoldPosition(hauler, hold: true);
        IssueHaulerDestination(hauler, job.DeliveryStagingPoint);
        return true;
    }

    /// <summary>
    /// The manual UNLOAD half (M15, O48): sets the payload the hauler is carrying down on the hauler's current spot
    /// (the same 10 s handling step as RELOCATE), then releases the hauler.
    /// </summary>
    internal void BeginUnload()
    {
        if (NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active)
        {
            SetStatus("Towing is host-only.");
            return;
        }

        Unit? selected = selectionService.FocusedSelection;
        if (selected is not GroundVehicle hauler)
        {
            return;
        }

        for (int i = 0; i < jobs.Count; i++)
        {
            RelocationJob job = jobs[i];
            if (ReferenceEquals(job.Tractor, hauler) && job.Stage == RelocationStage.Carried)
            {
                job.Destination = hauler.GlobalPosition();
                job.DeliveryStagingPoint = hauler.GlobalPosition();
                job.Stage = RelocationStage.Unloading;
                job.StageCompleteAt = Time.unscaledTime + HandlingSeconds;
                IssueHaulerDestination(hauler, hauler.GlobalPosition());
                SetStatus("Unloading payload (10 seconds).");
                return;
            }
        }
    }

    internal bool IsRelocating(Unit? trailer)
    {
        for (int i = 0; i < jobs.Count; i++)
        {
            if (ReferenceEquals(jobs[i].Trailer, trailer))
            {
                return true;
            }
        }

        return pendingRelocation != null && ReferenceEquals(pendingRelocation.Trailer, trailer);
    }

    internal bool HasAvailableHauler(Unit? unit)
    {
        if (unit is not GroundVehicle trailer || !IsMoveableTrailer(trailer))
        {
            return false;
        }

        if (ReferenceEquals(availabilityTrailer, trailer) && Time.unscaledTime < nextAvailabilityCheckAt)
        {
            return cachedHaulerAvailable;
        }

        availabilityTrailer = trailer;
        cachedHaulerAvailable = TryFindTractor(trailer, out _);
        nextAvailabilityCheckAt = Time.unscaledTime + UpdateIntervalSeconds;
        return cachedHaulerAvailable;
    }

    internal void BeginRelocation()
    {
        if (NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active)
        {
            SetStatus("Mobile emplacements are host-only.");
            return;
        }

        Unit? selected = selectionService.FocusedSelection;
        if (!IsMoveablePayload(selected) || selected is not GroundVehicle trailer)
        {
            SetStatus("Select a friendly static trailer or container first.");
            return;
        }

        if (IsRelocating(trailer))
        {
            SetStatus("This trailer already has a relocation order.");
            return;
        }

        if (!TryFindTractor(trailer, out GroundVehicle tractor))
        {
            CommanderUnitClass payloadClass = CommanderUnitClassCatalog.Classify(trailer.definition as VehicleDefinition);
            SetStatus($"No idle HLT/MSV {CommanderUnitClassCatalog.HaulerFamilyName(payloadClass)} is available to bring in.");
            return;
        }

        pendingRelocation = new PendingRelocation(trailer, tractor);
        destinationArmed = false;
        availabilityTrailer = null;
        SetStatus("Right-click the new emplacement position in the world or on the map. ESC cancels.");
    }

    internal bool TrySetDestinationFromWorld(Vector2 screenPosition)
    {
        PendingRelocation? pending = pendingRelocation;
        if (pending == null)
        {
            return false;
        }

        // A click on a map projects its world point (M12-B), so the new emplacement can be placed from the map too.
        if (!CommanderGameAccess.TryResolveOrderPoint(screenPosition, out GlobalPosition destination))
        {
            SetStatus("No valid terrain position was found.");
            return true;
        }

        pendingRelocation = null;
        destinationArmed = false;
        if (pending.Trailer == null || pending.Trailer.disabled || pending.Tractor == null || pending.Tractor.disabled)
        {
            SetStatus("The trailer or tractor is no longer available.");
            return true;
        }

        RelocationJob job = new(pending.Trailer, pending.Tractor, destination);
        jobs.Add(job);
        reservedHaulers.Add(pending.Tractor);
        CommanderGameAccess.SetUnitHoldPosition(pending.Tractor, hold: true);
        IssueHaulerDestination(pending.Tractor, job.PickupStagingPoint);
        SetStatus($"{CommanderGameAccess.GetUnitLabel(pending.Tractor)} dispatched to load the payload.");
        return true;
    }

    private bool UpdateJob(RelocationJob job)
    {
        if (job.Tractor == null || job.Tractor.disabled)
        {
            RestoreTrailer(job, job.GetSafeRestorePosition());
            SetStatus("Relocation failed: tractor lost. The trailer was restored.");
            return true;
        }

        switch (job.Stage)
        {
            case RelocationStage.ApproachingPickup:
                if (job.Trailer == null || job.Trailer.disabled)
                {
                    SetStatus("Relocation cancelled: payload unavailable.");
                    return true;
                }

                if (HasArrived(job.Tractor, job.PickupStagingPoint))
                {
                    job.Stage = RelocationStage.Loading;
                    job.StageCompleteAt = Time.unscaledTime + HandlingSeconds;
                    IssueHaulerDestination(job.Tractor, job.Tractor.GlobalPosition());
                    SetStatus("Loading payload (10 seconds).");
                }
                break;

            case RelocationStage.Loading:
                if (job.Trailer == null || job.Trailer.disabled)
                {
                    SetStatus("Relocation cancelled: payload unavailable.");
                    return true;
                }

                if (Time.unscaledTime < job.StageCompleteAt)
                {
                    break;
                }

                job.CaptureTrailerState();
                RemoveTransportedTrailer(job);
                if (!job.HasDestination)
                {
                    // Manual LOAD (M15): the hauler keeps the payload until the player finds a spot and picks UNLOAD.
                    job.Stage = RelocationStage.Carried;
                    SetStatus($"{CommanderGameAccess.GetUnitLabel(job.Tractor)} is carrying the payload. Move it and UNLOAD, or RELOCATE it.");
                    break;
                }

                job.Stage = RelocationStage.Transporting;
                job.StageStartedAt = Time.unscaledTime;
                IssueHaulerDestination(job.Tractor, job.DeliveryStagingPoint);
                SetStatus("Payload loaded. Hauler moving to destination.");
                break;

            case RelocationStage.Carried:
                // Waiting for the player: a normal move order drives the hauler around, UNLOAD sets the payload down.
                break;

            case RelocationStage.Transporting:
                if (HasArrived(job.Tractor, job.DeliveryStagingPoint))
                {
                    job.Stage = RelocationStage.Unloading;
                    job.StageCompleteAt = Time.unscaledTime + HandlingSeconds;
                    IssueHaulerDestination(job.Tractor, job.Tractor.GlobalPosition());
                    SetStatus("Deploying payload (10 seconds).");
                    break;
                }

                // A destination the hauler cannot reach (blocked, across water) must never eat the payload: after the
                // timeout the payload is set down behind the hauler where it stands (M15 revision, the SLMMR report).
                if (Time.unscaledTime - job.StageStartedAt > CarryTimeoutSeconds)
                {
                    if (!RestoreTrailer(job, job.BehindTractor()))
                    {
                        return false;
                    }

                    CommanderGameAccess.SetUnitHoldPosition(job.Tractor, hold: false);
                    SetStatus("The destination could not be reached; the payload was set down where the hauler stands.");
                    return true;
                }
                break;

            case RelocationStage.Unloading:
                if (Time.unscaledTime < job.StageCompleteAt)
                {
                    break;
                }

                // The payload is set down **behind the hauler** (a trailer trails its tractor, M15 revision): placing
                // it at the centre left it intersecting the hauler whenever the two stopped close together, and the
                // clipping made the physics engine throw both of them around.
                GlobalPosition restorePoint = job.Tractor != null && !job.Tractor.disabled
                    ? job.BehindTractor()
                    : job.Destination;
                if (!RestoreTrailer(job, restorePoint))
                {
                    SetStatus("Payload deployment failed; it will be restored when the order is cancelled.");
                    return false;
                }

                if (job.Tractor == null || job.Tractor.disabled)
                {
                    return true;
                }

                Vector3 clearDirection = job.Tractor.transform.forward;
                clearDirection.y = 0f;
                if (clearDirection.sqrMagnitude < 0.1f)
                {
                    clearDirection = Vector3.forward;
                }
                CommanderGameAccess.SetUnitHoldPosition(job.Tractor, hold: false);
                IssueHaulerDestination(job.Tractor,
                    (job.Tractor.transform.position + clearDirection.normalized * 25f).ToGlobalPosition());
                SetStatus("Payload deployed. Hauler released.");
                return true;
        }

        return false;
    }

    /// <summary>
    /// The idle hauler of the right class within reach of a payload: a tractor for a trailer, a flatbed for a
    /// container (M15, D53). A hauler of the other class is refused instead of silently towing the wrong thing.
    /// </summary>
    private bool TryFindTractor(GroundVehicle trailer, out GroundVehicle tractor)
    {
        tractor = null!;
        FactionHQ? hq = CommanderGameAccess.GetLocalHq();
        if (hq?.factionUnits == null)
        {
            return false;
        }

        CommanderUnitClass payloadClass = CommanderUnitClassCatalog.Classify(trailer.definition as VehicleDefinition);
        if (payloadClass == CommanderUnitClass.None)
        {
            return false;
        }

        // Any distance (owner request after the M15 play-test): RELOCATE brings in the nearest matching hauler
        // wherever it stands. The manual LOAD cell keeps its 300 m reach.
        float bestDistance = float.MaxValue;
        foreach (PersistentID unitId in hq.factionUnits)
        {
            if (!unitId.TryGetUnit(out Unit unit)
                || unit is not GroundVehicle vehicle
                || vehicle.disabled
                || reservedHaulers.Contains(vehicle)
                || !CommanderUnitClassCatalog.CanHaul(vehicle.definition, payloadClass)
                || !IsIdle(vehicle))
            {
                continue;
            }

            float distance = CommanderGameAccess.HorizontalDistance(vehicle.transform.position, trailer.transform.position);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                tractor = vehicle;
            }
        }

        return tractor != null;
    }

    /// <summary>
    /// The nearest payload of the hauler's class within reach that is not already being towed and not itself a
    /// hauler (M15). Used by the manual LOAD cell.
    /// </summary>
    private bool TryFindPayload(GroundVehicle hauler, out GroundVehicle payload)
    {
        payload = null!;
        FactionHQ? hq = CommanderGameAccess.GetLocalHq();
        if (hq?.factionUnits == null)
        {
            return false;
        }

        CommanderUnitClass wanted = HaulerPayloadClass(hauler);
        float bestDistance = float.MaxValue;
        foreach (PersistentID unitId in hq.factionUnits)
        {
            if (!unitId.TryGetUnit(out Unit unit)
                || unit is not GroundVehicle vehicle
                || vehicle.disabled
                || ReferenceEquals(vehicle, hauler)
                || reservedHaulers.Contains(vehicle)
                || CommanderUnitClassCatalog.Classify(vehicle.definition as VehicleDefinition) != wanted
                || IsRelocating(vehicle))
            {
                continue;
            }

            float distance = CommanderGameAccess.HorizontalDistance(vehicle.transform.position, hauler.transform.position);
            if (distance <= TractorRange && distance < bestDistance)
            {
                bestDistance = distance;
                payload = vehicle;
            }
        }

        return payload != null;
    }

    internal static bool IsReservedHauler(Unit? unit)
    {
        return Instance != null
            && unit is GroundVehicle vehicle
            && Instance.reservedHaulers.Contains(vehicle)
            && !Instance.IsWaitingWithPayload(vehicle);
    }

    /// <summary>
    /// True while the hauler stands loaded and waits for the player (M15, O48): the manual LOAD left it carrying a
    /// payload, so the player owns its moves (drive anywhere, then UNLOAD) instead of the job driving it.
    /// </summary>
    private bool IsWaitingWithPayload(GroundVehicle hauler)
    {
        for (int i = 0; i < jobs.Count; i++)
        {
            RelocationJob job = jobs[i];
            if (ReferenceEquals(job.Tractor, hauler) && job.Stage == RelocationStage.Carried)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True when a destination order on this command component must be swallowed because the
    /// vehicle is a hauler this service drives itself. Called from a Harmony prefix on
    /// <c>UnitCommand.SetDestination</c>, which the base game invokes from AI code paths
    /// (<c>RearmVehicleAI.LeaveDepot</c>) that can outlive the command component: a destroyed or
    /// never-attached command must read as "not a reserved hauler" instead of throwing, and the
    /// prefix must never abort the vanilla call.
    /// </summary>
    internal static bool ShouldBlockDestination(UnitCommand? command)
    {
        CommanderMobileEmplacementService? service = Instance;
        if (service == null || service.issuingInternalHaulerCommand)
        {
            return false;
        }

        // NetworkBehaviour derives from UnityEngine.Object, so this also covers a component that
        // was destroyed while its vehicle's AI kept running.
        if (command == null)
        {
            return false;
        }

        return IsReservedHauler(command.GetComponent<Unit>());
    }

    private void IssueHaulerDestination(GroundVehicle hauler, GlobalPosition destination)
    {
        issuingInternalHaulerCommand = true;
        try
        {
            hauler.UnitCommand?.SetDestination(destination, playerCommand: false);
        }
        finally
        {
            issuingInternalHaulerCommand = false;
        }
    }

    private static bool IsIdle(GroundVehicle vehicle)
    {
        if (Mathf.Abs(vehicle.speed) > 1.5f)
        {
            return false;
        }

        return !CommanderGameAccess.TryGetCurrentCommandPosition(vehicle, out GlobalPosition command)
            || CommanderGameAccess.HorizontalDistance(vehicle.transform.position, command.ToLocalPosition()) <= 20f;
    }

    private static bool HasArrived(GroundVehicle vehicle, GlobalPosition destination)
    {
        return CommanderGameAccess.HorizontalDistance(vehicle.transform.position, destination.ToLocalPosition()) <= ArrivalDistance
            && Mathf.Abs(vehicle.speed) <= 2f;
    }

    private static void RemoveTransportedTrailer(RelocationJob job)
    {
        GroundVehicle? trailer = job.Trailer;
        if (trailer == null)
        {
            return;
        }

        job.LastTrailerPosition = trailer.GlobalPosition();
        UnityEngine.Object.Destroy(trailer.gameObject);
        job.Trailer = null;
    }

    private static bool RestoreTrailer(RelocationJob job, GlobalPosition position)
    {
        if (job.Trailer != null && !job.Trailer.disabled)
        {
            return true;
        }

        if (!job.TrailerRemoved)
        {
            return true;
        }

        if (job.Definition?.unitPrefab == null || job.Hq == null || NetworkSceneSingleton<Spawner>.i == null)
        {
            LogRestoreFailure(job, job.Definition?.unitPrefab == null ? "no prefab" : job.Hq == null ? "no faction" : "no spawner");
            return false;
        }

        Quaternion rotation = Quaternion.Euler(0f, job.Tractor != null ? job.Tractor.transform.eulerAngles.y : job.OriginalRotation.eulerAngles.y, 0f);
        Vector3 requestedLocal = position.ToLocalPosition();
        Vector3 groundLocal = requestedLocal - Vector3.up * job.Definition.spawnOffset.y;
        if (Physics.Raycast(
            requestedLocal + Vector3.up * 250f,
            Vector3.down,
            out RaycastHit groundHit,
            1000f,
            PhysicsLayers.StaticsMask,
            QueryTriggerInteraction.Ignore))
        {
            groundLocal = groundHit.point;
        }

        GroundVehicle restored = NetworkSceneSingleton<Spawner>.i.SpawnVehicle(
            job.Definition.unitPrefab,
            (groundLocal + Vector3.up * job.Definition.spawnOffset.y).ToGlobalPosition(),
            rotation,
            Vector3.zero,
            job.Hq,
            job.UniqueName,
            job.Skill,
            holdPosition: true,
            null);
        if (restored == null)
        {
            LogRestoreFailure(job, "the spawner returned no unit");
            return false;
        }

        int stationCount = Mathf.Min(restored.weaponStations.Count, job.WeaponAmmo.Length);
        for (int i = 0; i < stationCount; i++)
        {
            WeaponStation station = restored.weaponStations[i];
            int[] savedAmmo = job.WeaponAmmo[i];
            int weaponCount = Mathf.Min(station.Weapons.Count, savedAmmo.Length);
            for (int weaponIndex = 0; weaponIndex < weaponCount; weaponIndex++)
            {
                Weapon weapon = station.Weapons[weaponIndex];
                if (weapon != null)
                {
                    weapon.ammo = Mathf.Clamp(savedAmmo[weaponIndex], 0, weapon.GetFullAmmo());
                }
            }

            station.AccountAmmo();
            station.Updated();
        }

        Rearmer[] restoredRearmers = restored.GetComponentsInChildren<Rearmer>(true);
        int rearmerCount = Mathf.Min(restoredRearmers.Length, job.RearmerCapacities.Length);
        for (int i = 0; i < rearmerCount; i++)
        {
            Rearmer rearmer = restoredRearmers[i];
            if (rearmer != null)
            {
                rearmer.SetCapacity(Mathf.Clamp(job.RearmerCapacities[i], 0f, rearmer.GetMaxCapacity()));
            }
        }

        Radar[] radars = restored.GetComponentsInChildren<Radar>();
        for (int i = 0; i < radars.Length; i++)
        {
            radars[i].activated = job.RadarOnline;
            radars[i].enabled = job.RadarOnline;
        }

        job.Trailer = restored;
        job.TrailerRemoved = false;
        job.LastTrailerPosition = restored.GlobalPosition();

        // The payload left the ownership registry while it was carried (the object is gone); put its registration
        // and paid price back so the restored unit stays the Commander's (M15 revision).
        if (job.Hq != null)
        {
            CommanderOwnershipService.Register(job.Hq, restored, job.Paid);
        }

        return true;
    }

    private static readonly HashSet<string> loggedRestoreFailures = new();

    /// <summary>One warning per unit definition when a carried payload cannot be put back, so the log names it.</summary>
    private static void LogRestoreFailure(RelocationJob job, string reason)
    {
        string key = job.Definition != null ? CommanderGameAccess.GetDefinitionKey(job.Definition) : job.UniqueName;
        string signature = (key.Length > 0 ? key : "payload") + "|" + reason;
        if (!loggedRestoreFailures.Add(signature))
        {
            return;
        }

        CommanderPlugin.Log.LogWarning(
            $"Commander towing: could not restore the carried payload '{key}': {reason}.");
    }

    private void SetStatus(string text)
    {
        statusText = text;
        statusUntil = Time.unscaledTime + StatusDurationSeconds;
    }

    private sealed class PendingRelocation
    {
        internal PendingRelocation(GroundVehicle trailer, GroundVehicle tractor)
        {
            Trailer = trailer;
            Tractor = tractor;
        }

        internal GroundVehicle Trailer { get; }
        internal GroundVehicle Tractor { get; }
    }

    private sealed class RelocationJob
    {
        /// <summary>
        /// A relocation job. <paramref name="destination"/> is optional (M15): a manual LOAD passes none, so the job
        /// stops in <see cref="RelocationStage.Carried"/> after loading and the UNLOAD cell sets the payload down.
        /// </summary>
        internal RelocationJob(GroundVehicle trailer, GroundVehicle tractor, GlobalPosition? destination)
        {
            Trailer = trailer;
            Tractor = tractor;
            HasDestination = destination.HasValue;
            Destination = destination ?? trailer.GlobalPosition();
            LastTrailerPosition = trailer.GlobalPosition();
            OriginalRotation = trailer.transform.rotation;
            Hq = trailer.NetworkHQ;
            Paid = CommanderOwnershipService.TryGetPaid(trailer.persistentID.Id, out float paid) ? paid : 0f;
            Definition = trailer.definition as VehicleDefinition;
            UniqueName = trailer.UniqueName;
            Skill = trailer.skill;

            Vector3 pickupDirection = tractor.transform.position - trailer.transform.position;
            pickupDirection.y = 0f;
            if (pickupDirection.sqrMagnitude < 0.1f)
            {
                pickupDirection = trailer.transform.forward;
            }
            PickupStagingPoint = (trailer.transform.position + pickupDirection.normalized * StagingDistance).ToGlobalPosition();

            Vector3 destinationLocal = Destination.ToLocalPosition();
            Vector3 deliveryDirection = tractor.transform.position - destinationLocal;
            deliveryDirection.y = 0f;
            if (deliveryDirection.sqrMagnitude < 0.1f)
            {
                deliveryDirection = -tractor.transform.forward;
            }
            DeliveryStagingPoint = (destinationLocal + deliveryDirection.normalized * StagingDistance).ToGlobalPosition();
        }

        internal GroundVehicle? Trailer { get; set; }
        internal GroundVehicle Tractor { get; }
        internal bool HasDestination { get; }
        internal GlobalPosition Destination { get; set; }
        internal GlobalPosition PickupStagingPoint { get; }
        internal GlobalPosition DeliveryStagingPoint { get; set; }
        internal GlobalPosition LastTrailerPosition { get; set; }
        internal Quaternion OriginalRotation { get; }
        internal FactionHQ? Hq { get; }
        internal float Paid { get; }
        internal VehicleDefinition? Definition { get; }
        internal string UniqueName { get; }
        internal float Skill { get; }
        internal RelocationStage Stage { get; set; }
        internal float StageStartedAt { get; set; }
        internal float StageCompleteAt { get; set; }
        internal int[][] WeaponAmmo { get; private set; } = Array.Empty<int[]>();
        internal float[] RearmerCapacities { get; private set; } = Array.Empty<float>();
        internal bool RadarOnline { get; private set; } = true;
        internal bool TrailerRemoved { get; set; }

        internal void CaptureTrailerState()
        {
            if (Trailer == null)
            {
                return;
            }

            WeaponAmmo = new int[Trailer.weaponStations.Count][];
            for (int i = 0; i < WeaponAmmo.Length; i++)
            {
                WeaponStation station = Trailer.weaponStations[i];
                WeaponAmmo[i] = new int[station.Weapons.Count];
                for (int weaponIndex = 0; weaponIndex < station.Weapons.Count; weaponIndex++)
                {
                    Weapon weapon = station.Weapons[weaponIndex];
                    WeaponAmmo[i][weaponIndex] = weapon?.ammo ?? 0;
                }
            }

            Rearmer[] rearmers = Trailer.GetComponentsInChildren<Rearmer>(true);
            RearmerCapacities = new float[rearmers.Length];
            for (int i = 0; i < rearmers.Length; i++)
            {
                RearmerCapacities[i] = rearmers[i]?.Capacity ?? 0f;
            }

            Radar[] radars = Trailer.GetComponentsInChildren<Radar>();
            RadarOnline = radars.Length == 0;
            for (int i = 0; i < radars.Length; i++)
            {
                RadarOnline |= radars[i] != null && radars[i].activated;
            }

            TrailerRemoved = true;
        }

        internal GlobalPosition GetSafeRestorePosition()
        {
            if (Tractor != null && !Tractor.disabled && TrailerRemoved)
            {
                return BehindTractor();
            }

            return LastTrailerPosition;
        }

        /// <summary>
        /// The point behind the hauler where the payload is set down (M15 revision): a trailer trails its tractor,
        /// it is never spawned intersecting it. The separation covers both bodies' lengths plus a margin, so the two
        /// never overlap and the physics engine cannot throw them apart.
        /// </summary>
        internal GlobalPosition BehindTractor()
        {
            if (Tractor == null || Tractor.disabled)
            {
                return LastTrailerPosition;
            }

            Vector3 forward = Tractor.transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.01f)
            {
                forward = Quaternion.Euler(0f, Tractor.transform.eulerAngles.y, 0f) * Vector3.forward;
            }

            forward.Normalize();
            float payloadLength = Definition != null ? Mathf.Max(Definition.length, 4f) : 8f;
            float haulerLength = Tractor.definition != null ? Mathf.Max(Tractor.definition.length, 4f) : 4f;
            float separation = payloadLength * 0.5f + haulerLength * 0.5f + 6f;
            return (Tractor.transform.position - forward * separation).ToGlobalPosition();
        }
    }

    private enum RelocationStage
    {
        ApproachingPickup,
        Loading,
        Transporting,
        Unloading,

        /// <summary>Loaded by the manual LOAD cell and waiting for the player (M15, O48): no destination set yet.</summary>
        Carried,
    }
}
