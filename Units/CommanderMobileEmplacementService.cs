using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Trailer towing and container transport (M17, O51, D53 revision): the editable class catalog decides which
/// payloads are trailers and which are containers, and each payload is attached to its matching hauler as a
/// visible carried object (a trailer behind the tractor, a container on top of the flatbed). The payload stays
/// alive in the world but frozen while attached, so it never intersects the hauler or gets thrown around by
/// physics. The order queue drives LOAD and UNLOAD as ordinary queueable commands; this service owns the
/// attachment records, the 10 s handling timers and the synced carry entries the HUD and visuals read.
/// </summary>
internal sealed class CommanderMobileEmplacementService
{
    /// <summary>How close a hauler has to be to start a LOAD without driving first, in metres.</summary>
    internal const float LoadReachMeters = 30f;

    /// <summary>Where a LOAD order parks a distant hauler relative to the payload, in metres.</summary>
    private const float PickupOffsetMeters = 14f;

    /// <summary>Extra distance past the drop point the hauler parks at so it stays clear of the unloaded payload.</summary>
    private const float UnloadClearanceMeters = 6f;

    /// <summary>How long a load or an unload takes, in seconds.</summary>
    internal const float HandlingSeconds = 10f;

    private const float UpdateIntervalSeconds = 0.5f;
    private const float StatusDurationSeconds = 5f;

    private readonly CommanderSelectionService selectionService;
    private readonly Dictionary<uint, CarryRecord> recordsByHauler = new();
    private readonly Dictionary<uint, CarryRecord> recordsByPayload = new();
    private readonly List<CarryRecord> recordScratch = new();
    private readonly HashSet<FactionHQ> syncedCarryHqs = new();
    private readonly Dictionary<FactionHQ, List<CommanderCarryEntry>> carryGroups = new();
    private readonly List<FactionHQ> hqScratch = new();

    private PendingRelocation? pendingRelocation;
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

    internal string StatusText => Time.unscaledTime <= statusUntil ? statusText : string.Empty;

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
        recordsByHauler.Clear();
        recordsByPayload.Clear();
        recordScratch.Clear();
        syncedCarryHqs.Clear();
        carryGroups.Clear();
        hqScratch.Clear();
        statusText = string.Empty;
        availabilityTrailer = null;
        cachedHaulerAvailable = false;
        nextAvailabilityCheckAt = 0f;
        CommanderCarryVisualService.ResetSession();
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

    /// <summary>Server tick: advances the 10 s load/unload handling timers and mirrors the carries into state.</summary>
    internal void TickPersistent()
    {
        if (!CommanderStateService.IsServer)
        {
            return;
        }

        if (!CommanderScheduler.IsDue(ref nextUpdateAt, UpdateIntervalSeconds))
        {
            return;
        }

        recordScratch.Clear();
        recordScratch.AddRange(recordsByHauler.Values);
        for (int i = 0; i < recordScratch.Count; i++)
        {
            CarryRecord record = recordScratch[i];
            if (record.Hauler == null || record.Hauler.disabled)
            {
                if (record.Attached && record.Payload != null && !record.Payload.disabled)
                {
                    ReleasePayloadOnServer(record.Payload);
                }

                RemoveRecord(record);
                SetStatus("The hauler was lost; the payload was released where it stood.");
                continue;
            }

            if (record.Payload == null || record.Payload.disabled)
            {
                RemoveRecord(record);
                SetStatus("The payload was lost; the hauler is free again.");
                continue;
            }

            if (record.Stage == CommanderCarryStage.Loading && Time.unscaledTime >= record.StageCompleteAt)
            {
                CompleteLoading(record);
                continue;
            }

            if (record.Stage == CommanderCarryStage.Unloading && Time.unscaledTime >= record.StageCompleteAt)
            {
                CompleteUnloading(record);
            }
        }

        // Always mirror: progress advances between stage changes and an emptied list has to clear on the client.
        PushCarriesToState();
    }

    /// <summary>
    /// True when this unit is a payload the towing system can move: a trailer-like or container-like unit per the
    /// editable class lists (M15, D53) and friendly to the local player.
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

    /// <summary>True when the unit's definition is a trailer or container, independent of faction (server checks).</summary>
    internal static bool IsPayloadUnit(Unit? unit)
    {
        return unit is GroundVehicle vehicle
            && CommanderUnitClassCatalog.IsPayload(vehicle.definition as VehicleDefinition);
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
    internal static CommanderUnitClass HaulerPayloadClass(Unit hauler)
    {
        return hauler.definition is VehicleDefinition definition && CommanderUnitClassCatalog.IsFlatbed(definition)
            ? CommanderUnitClass.Container
            : CommanderUnitClass.Trailer;
    }

    /// <summary>True when the hauler and the payload are the right pair (tractor/trailer or flatbed/container).</summary>
    internal static bool CanHaulPayload(Unit? hauler, Unit? payload)
    {
        if (hauler is not GroundVehicle haulerVehicle
            || payload is not GroundVehicle payloadVehicle
            || !IsHaulerUnit(haulerVehicle)
            || !IsPayloadUnit(payloadVehicle))
        {
            return false;
        }

        CommanderUnitClass payloadClass = CommanderUnitClassCatalog.Classify(payloadVehicle.definition as VehicleDefinition);
        return payloadClass != CommanderUnitClass.None
            && CommanderUnitClassCatalog.CanHaul(haulerVehicle.definition, payloadClass);
    }

    /// <summary>The current stage of a hauler's active carry, if it has one (M17, O51).</summary>
    internal bool TryGetStage(GroundVehicle? hauler, out CommanderCarryStage stage)
    {
        if (hauler != null && recordsByHauler.TryGetValue(hauler.persistentID.Id, out CarryRecord record))
        {
            stage = record.Stage;
            return true;
        }

        stage = default;
        return false;
    }

    /// <summary>True while this hauler has a payload physically attached (towed or carried).</summary>
    internal bool IsCarrying(Unit? hauler)
    {
        return hauler is GroundVehicle vehicle
            && recordsByHauler.TryGetValue(vehicle.persistentID.Id, out CarryRecord record)
            && record.Attached;
    }

    /// <summary>True while this hauler has a LOAD or UNLOAD handling timer in progress.</summary>
    internal bool IsHandling(Unit? hauler)
    {
        return hauler is GroundVehicle vehicle
            && recordsByHauler.TryGetValue(vehicle.persistentID.Id, out CarryRecord record)
            && (record.Stage == CommanderCarryStage.Loading || record.Stage == CommanderCarryStage.Unloading);
    }

    /// <summary>The attached payload of a hauler, if any.</summary>
    internal bool TryGetCarriedPayload(Unit? hauler, out GroundVehicle payload)
    {
        payload = null!;
        if (hauler is not GroundVehicle vehicle
            || !recordsByHauler.TryGetValue(vehicle.persistentID.Id, out CarryRecord record)
            || !record.Attached)
        {
            return false;
        }

        payload = record.Payload;
        return payload != null && !payload.disabled;
    }

    /// <summary>True while this payload is in any active carry (approaching, loading, attached or unloading).</summary>
    internal bool IsPayloadBusy(Unit? payload)
    {
        return payload is GroundVehicle vehicle && recordsByPayload.ContainsKey(vehicle.persistentID.Id);
    }

    /// <summary>True while this hauler has any active load/unload record.</summary>
    internal bool IsHaulerBusy(Unit? hauler)
    {
        return hauler is GroundVehicle vehicle && recordsByHauler.ContainsKey(vehicle.persistentID.Id);
    }

    /// <summary>
    /// Server validation of a LOAD order before it is queued (M17, O51): a matching hauler with no current payload
    /// and a free trailer/container of the hauler's class. An out-of-range pair is allowed - the order fast-moves
    /// the hauler to the payload first.
    /// </summary>
    internal bool CanQueueLoad(FactionHQ? hq, Unit? hauler, Unit? payload, out string error)
    {
        if (hq == null || hauler is not GroundVehicle haulerVehicle || !IsHaulerUnit(haulerVehicle))
        {
            error = "Select a tractor or flatbed first.";
            return false;
        }

        if (payload is not GroundVehicle payloadVehicle || !IsPayloadUnit(payloadVehicle))
        {
            error = "That is not a trailer or container.";
            return false;
        }

        if (!CommanderGameAccess.IsFriendlyUnit(payloadVehicle, hq))
        {
            error = "That payload is not yours.";
            return false;
        }

        if (!CanHaulPayload(haulerVehicle, payloadVehicle))
        {
            CommanderUnitClass payloadClass = CommanderUnitClassCatalog.Classify(payloadVehicle.definition as VehicleDefinition);
            error = $"A {CommanderUnitClassCatalog.HaulerFamilyName(payloadClass)} cannot load that payload.";
            return false;
        }

        if (recordsByHauler.ContainsKey(haulerVehicle.persistentID.Id))
        {
            error = "That hauler is already carrying or handling a payload.";
            return false;
        }

        if (recordsByPayload.ContainsKey(payloadVehicle.persistentID.Id))
        {
            error = "That payload already has a hauler.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    /// <summary>Server validation of an UNLOAD order before it is queued (M17, O51).</summary>
    internal bool CanQueueUnload(FactionHQ? hq, Unit? hauler, bool allowPendingLoad, out string error)
    {
        if (hq == null || hauler is not GroundVehicle haulerVehicle || !IsHaulerUnit(haulerVehicle))
        {
            error = "Select a loaded tractor or flatbed first.";
            return false;
        }

        if (IsCarrying(haulerVehicle) || allowPendingLoad)
        {
            error = string.Empty;
            return true;
        }

        error = "That hauler is not carrying a trailer or container.";
        return false;
    }

    /// <summary>
    /// Server: opens the approach record for a LOAD order (M17, O51) - the indicator shows the hauler driving to
    /// the payload until the 10 s load starts. Returns false when the pair is no longer valid.
    /// </summary>
    internal bool BeginLoadOrder(FactionHQ? hq, GroundVehicle hauler, Unit? payload)
    {
        if (payload is GroundVehicle existingPayload
            && recordsByHauler.TryGetValue(hauler.persistentID.Id, out CarryRecord existing)
            && ReferenceEquals(existing.Payload, existingPayload)
            && !existing.Attached)
        {
            return true;
        }

        if (!CanQueueLoad(hq, hauler, payload, out _) || payload is not GroundVehicle payloadVehicle)
        {
            return false;
        }

        var record = new CarryRecord
        {
            Hauler = hauler,
            Payload = payloadVehicle,
            PayloadClass = CommanderUnitClassCatalog.Classify(payloadVehicle.definition as VehicleDefinition),
            Mode = CommanderUnitClassCatalog.IsFlatbed(hauler.definition as VehicleDefinition)
                ? CommanderCarryMode.Container
                : CommanderCarryMode.Trailer,
            Stage = CommanderCarryStage.Approaching,
            Attached = false,
        };
        recordsByHauler[hauler.persistentID.Id] = record;
        recordsByPayload[payloadVehicle.persistentID.Id] = record;
        PushCarriesToState();
        return true;
    }

    /// <summary>Server: starts the 10 s load handling step for an existing approach record.</summary>
    internal bool TryStartLoading(GroundVehicle hauler, out GroundVehicle payload)
    {
        payload = null!;
        if (!recordsByHauler.TryGetValue(hauler.persistentID.Id, out CarryRecord record)
            || record.Attached
            || record.Payload == null
            || record.Payload.disabled)
        {
            return false;
        }

        payload = record.Payload;
        record.Stage = CommanderCarryStage.Loading;
        record.StageStartedAt = Time.unscaledTime;
        record.StageCompleteAt = Time.unscaledTime + HandlingSeconds;
        HoldHauler(hauler);
        SetStatus($"{CommanderGameAccess.GetUnitLabel(hauler)} is loading the {CommanderGameAccess.GetUnitLabel(payload)}.");
        PushCarriesToState();
        return true;
    }

    /// <summary>Server: starts the 10 s unload handling step for a loaded hauler at a clicked earth point.</summary>
    internal bool TryStartUnloading(GroundVehicle hauler, GlobalPosition destination)
    {
        if (!recordsByHauler.TryGetValue(hauler.persistentID.Id, out CarryRecord record) || !record.Attached)
        {
            return false;
        }

        record.Stage = CommanderCarryStage.Unloading;
        record.StageStartedAt = Time.unscaledTime;
        record.StageCompleteAt = Time.unscaledTime + HandlingSeconds;
        record.UnloadSpot = destination;
        HoldHauler(hauler);
        SetStatus($"{CommanderGameAccess.GetUnitLabel(hauler)} is unloading the {CommanderGameAccess.GetUnitLabel(record.Payload)}.");
        PushCarriesToState();
        return true;
    }

    /// <summary>
    /// Server: puts a freshly spawned payload straight onto its hauler (M17, paired spawn) - attached from the
    /// moment it exists, no 10 s load on the apron.
    /// </summary>
    internal bool AttachPayloadNow(GroundVehicle payload, GroundVehicle hauler)
    {
        if (payload == null || hauler == null || payload.disabled || hauler.disabled
            || !CanHaulPayload(hauler, payload)
            || recordsByHauler.ContainsKey(hauler.persistentID.Id)
            || recordsByPayload.ContainsKey(payload.persistentID.Id))
        {
            return false;
        }

        var record = new CarryRecord
        {
            Hauler = hauler,
            Payload = payload,
            PayloadClass = CommanderUnitClassCatalog.Classify(payload.definition as VehicleDefinition),
            Mode = CommanderUnitClassCatalog.IsFlatbed(hauler.definition as VehicleDefinition)
                ? CommanderCarryMode.Container
                : CommanderCarryMode.Trailer,
            Stage = CommanderCarryStage.Carried,
            Attached = true,
        };
        recordsByHauler[hauler.persistentID.Id] = record;
        recordsByPayload[payload.persistentID.Id] = record;
        HoldPayload(payload);
        PushCarriesToState();
        return true;
    }

    /// <summary>
    /// Called when an order is replaced, cleared or taken over by a foreign destination (M17): a load still in
    /// progress is cancelled cleanly and an unload in progress returns to the carried state (the payload stays
    /// attached, so a player order never makes the hauler drop it by accident).
    /// </summary>
    internal void CancelHandlingForOrder(uint haulerUnitId)
    {
        if (haulerUnitId == 0u
            || !recordsByHauler.TryGetValue(haulerUnitId, out CarryRecord record))
        {
            return;
        }

        if (!record.Attached)
        {
            RemoveRecord(record);
            SetStatus("The load was cancelled.");
            PushCarriesToState();
            return;
        }

        if (record.Stage == CommanderCarryStage.Unloading)
        {
            record.Stage = CommanderCarryStage.Carried;
            record.StageCompleteAt = 0f;
            SetStatus($"{CommanderGameAccess.GetUnitLabel(record.Hauler)} stops unloading; the payload stays loaded.");
            PushCarriesToState();
        }
    }

    /// <summary>
    /// Server: sets an attached payload down where the hauler is (unload timeout or stray cleanup). Returns true
    /// when a payload was put down.
    /// </summary>
    internal bool SetDownPayloadSafely(GroundVehicle hauler)
    {
        if (!recordsByHauler.TryGetValue(hauler.persistentID.Id, out CarryRecord record) || !record.Attached)
        {
            return false;
        }

        if (record.Payload == null || record.Payload.disabled)
        {
            RemoveRecord(record);
            PushCarriesToState();
            return false;
        }

        Vector3 behind = CommanderCarryVisualService.BehindHauler(hauler, record.Payload);
        PlaceAndRelease(record.Payload, behind, Quaternion.Euler(0f, hauler.transform.eulerAngles.y, 0f));
        RemoveRecord(record);
        SetStatus("The destination could not be reached; the payload was set down beside the hauler.");
        PushCarriesToState();
        return true;
    }

    /// <summary>The approach point a LOAD order drives a distant hauler to (near the payload, on the hauler's side).</summary>
    internal static GlobalPosition GetLoadApproachPoint(GroundVehicle hauler, GroundVehicle payload)
    {
        Vector3 payloadPosition = payload.transform.position;
        Vector3 direction = hauler.transform.position - payloadPosition;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.01f)
        {
            direction = payload.transform.forward;
            direction.y = 0f;
        }

        direction.Normalize();
        Vector3 approach = payloadPosition + direction * PickupOffsetMeters;
        approach = SnapToGround(approach, payloadPosition.y);
        return approach.ToGlobalPosition();
    }

    /// <summary>
    /// Where an UNLOAD order parks the hauler (M17, O51): past the drop point by the body separation, so the
    /// attached trailer behind it (or the container lifted off its deck) lands exactly on the clicked spot and the
    /// hauler stays clear instead of overlapping it.
    /// </summary>
    internal static GlobalPosition GetUnloadStagingPoint(GroundVehicle hauler, GroundVehicle payload, GlobalPosition destination)
    {
        // Extra clearance past the body separation so the hauler's arrival tolerance can never leave it overlapping
        // the payload when the payload is set down on the clicked spot (M17, O51).
        float separation = Mathf.Max(6f, CommanderCarryVisualService.ComputeSeparation(hauler, payload)) + UnloadClearanceMeters;
        Vector3 destinationLocal = destination.ToLocalPosition();
        Vector3 approach = destinationLocal - hauler.transform.position;
        approach.y = 0f;
        if (approach.sqrMagnitude < 0.01f)
        {
            approach = hauler.transform.forward;
            approach.y = 0f;
        }

        approach.Normalize();
        Vector3 staging = destinationLocal + approach * separation;
        staging = SnapToGround(staging, destinationLocal.y);
        return staging.ToGlobalPosition();
    }

    private static Vector3 SnapToGround(Vector3 localPosition, float fallbackY)
    {
        Vector3 probe = new(localPosition.x, fallbackY, localPosition.z);
        if (Physics.Raycast(
            probe + Vector3.up * 250f,
            Vector3.down,
            out RaycastHit hit,
            1000f,
            PhysicsLayers.StaticsMask,
            QueryTriggerInteraction.Ignore))
        {
            return hit.point;
        }

        return probe;
    }

    internal bool IsRelocating(Unit? trailer)
    {
        if (trailer is GroundVehicle vehicle && (recordsByPayload.ContainsKey(vehicle.persistentID.Id)
                || recordsByHauler.ContainsKey(vehicle.persistentID.Id)))
        {
            return true;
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
            SetStatus("Towing is host-only.");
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

        FactionHQ? hq = pending.Tractor.NetworkHQ ?? CommanderGameAccess.GetLocalHq();
        uint haulerId = pending.Tractor.persistentID.Id;
        uint payloadId = pending.Trailer.persistentID.Id;
        GlobalPosition payloadPosition = pending.Trailer.transform.GlobalPosition();
        string loadError = string.Empty;
        if (hq == null
            || !CommanderOrderQueueService.TryQueueOrders(
                hq,
                new[] { haulerId },
                CommanderOrderKind.Load,
                payloadPosition,
                hasGroundDestination: true,
                default,
                hasWaterDestination: false,
                0f,
                append: false,
                payloadId,
                out loadError))
        {
            SetStatus(string.IsNullOrEmpty(loadError) ? "The relocation could not be queued." : loadError);
            return true;
        }

        if (!CommanderOrderQueueService.TryQueueOrders(
                hq,
                new[] { haulerId },
                CommanderOrderKind.Unload,
                destination,
                hasGroundDestination: true,
                default,
                hasWaterDestination: false,
                0f,
                append: true,
                0u,
                out string unloadError))
        {
            SetStatus(string.IsNullOrEmpty(unloadError) ? "The relocation unload could not be queued." : unloadError);
            return true;
        }

        SetStatus($"{CommanderGameAccess.GetUnitLabel(pending.Tractor)} dispatched to relocate the payload.");
        return true;
    }

    /// <summary>
    /// The idle hauler of the right class for a payload: a tractor for a trailer, a flatbed for a container (M15,
    /// D53). RELOCATE brings in the nearest matching hauler wherever it stands.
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

        float bestDistance = float.MaxValue;
        foreach (PersistentID unitId in hq.factionUnits)
        {
            if (!unitId.TryGetUnit(out Unit unit)
                || unit is not GroundVehicle vehicle
                || vehicle.disabled
                || recordsByHauler.ContainsKey(vehicle.persistentID.Id)
                || CommanderOrderQueueService.HasOrders(vehicle.persistentID.Id)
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
    /// True when a destination order on this command component must be swallowed because the hauler is in the
    /// middle of the mod's load/unload handling (M17). The order queue's own destination writes happen while
    /// driving, not while handling, so the player can still order a loaded hauler around.
    /// </summary>
    internal static bool ShouldBlockDestination(UnitCommand? command)
    {
        CommanderMobileEmplacementService? service = Instance;
        if (service == null || service.issuingInternalHaulerCommand)
        {
            return false;
        }

        if (command == null)
        {
            return false;
        }

        return service.IsHandling(command.GetComponent<Unit>());
    }

    private void HoldHauler(GroundVehicle hauler)
    {
        issuingInternalHaulerCommand = true;
        try
        {
            CommanderGameAccess.SetUnitHoldPosition(hauler, hold: true);
        }
        finally
        {
            issuingInternalHaulerCommand = false;
        }
    }

    private static void HoldPayload(GroundVehicle payload)
    {
        CommanderGameAccess.SetUnitHoldPosition(payload, hold: true);
        payload.SetWheelsLocked(true);
    }

    private static void ReleasePayloadOnServer(GroundVehicle payload)
    {
        if (payload == null || payload.disabled)
        {
            return;
        }

        CommanderGameAccess.SetUnitHoldPosition(payload, hold: false);
        payload.SetWheelsLocked(false);
    }

    private static void CompleteLoading(CarryRecord record)
    {
        record.Attached = true;
        record.Stage = CommanderCarryStage.Carried;
        record.StageStartedAt = Time.unscaledTime;
        record.StageCompleteAt = 0f;
        HoldPayload(record.Payload);
        Instance?.SetStatus(
            $"{CommanderGameAccess.GetUnitLabel(record.Hauler)} loaded the {CommanderGameAccess.GetUnitLabel(record.Payload)}.");
    }

    private static void CompleteUnloading(CarryRecord record)
    {
        GroundVehicle hauler = record.Hauler;
        GroundVehicle payload = record.Payload;
        Quaternion rotation = Quaternion.Euler(0f, hauler != null ? hauler.transform.eulerAngles.y : 0f, 0f);
        Instance?.PlaceAndRelease(payload, ResolveGroundPayloadPosition(payload, record.UnloadSpot), rotation);
        Instance?.RemoveRecord(record);
        Instance?.SetStatus(
            $"{CommanderGameAccess.GetUnitLabel(payload)} set down by the {CommanderGameAccess.GetUnitLabel(hauler)}.");
    }

    private void PlaceAndRelease(GroundVehicle payload, Vector3 position, Quaternion rotation)
    {
        CommanderCarryVisualService.PlacePayloadBeforeRelease(payload, position, rotation);
        ReleasePayloadOnServer(payload);
    }

    private static Vector3 ResolveGroundPayloadPosition(GroundVehicle payload, GlobalPosition spot)
    {
        Vector3 local = spot.ToLocalPosition();
        Vector3 ground = local;
        if (Physics.Raycast(
            local + Vector3.up * 250f,
            Vector3.down,
            out RaycastHit hit,
            1000f,
            PhysicsLayers.StaticsMask,
            QueryTriggerInteraction.Ignore))
        {
            ground = hit.point;
        }

        float spawnOffsetY = payload.definition != null ? payload.definition.spawnOffset.y : 0f;
        return ground + Vector3.up * spawnOffsetY;
    }

    private void RemoveRecord(CarryRecord record)
    {
        recordsByHauler.Remove(record.Hauler.persistentID.Id);
        if (record.Payload != null)
        {
            recordsByPayload.Remove(record.Payload.persistentID.Id);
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

    /// <summary>Server: copies the attached carries so the carry visual service can place them this frame.</summary>
    internal void CopyAttachedCarries(List<CommanderCarryEntry> into)
    {
        into.Clear();
        foreach (CarryRecord record in recordsByHauler.Values)
        {
            if (!record.Attached)
            {
                continue;
            }

            into.Add(CreateEntry(record));
        }
    }

    private CommanderCarryEntry CreateEntry(CarryRecord record)
    {
        float progress = 0f;
        if (record.Stage == CommanderCarryStage.Loading || record.Stage == CommanderCarryStage.Unloading)
        {
            float duration = Mathf.Max(0.01f, record.StageCompleteAt - record.StageStartedAt);
            progress = Mathf.Clamp01((Time.unscaledTime - record.StageStartedAt) / duration);
        }

        return new CommanderCarryEntry
        {
            HaulerUnitId = record.Hauler.persistentID.Id,
            PayloadUnitId = record.Payload != null ? record.Payload.persistentID.Id : 0u,
            Mode = (byte)record.Mode,
            Stage = (byte)record.Stage,
            Progress = progress,
            PayloadName = record.Payload != null ? CommanderGameAccess.GetUnitLabel(record.Payload) : string.Empty,
        };
    }

    /// <summary>Mirrors every active carry into its faction's synced state (M17, O51) for the HUD and the clients.</summary>
    private void PushCarriesToState()
    {
        if (!CommanderStateService.IsServer)
        {
            return;
        }

        foreach (KeyValuePair<FactionHQ, List<CommanderCarryEntry>> pair in carryGroups)
        {
            pair.Value.Clear();
        }

        hqScratch.Clear();
        foreach (CarryRecord record in recordsByHauler.Values)
        {
            if (record.Hauler == null || record.Payload == null)
            {
                continue;
            }

            FactionHQ? hq = record.Hauler.NetworkHQ ?? record.Payload.NetworkHQ;
            if (hq == null || hq.faction == null)
            {
                continue;
            }

            if (!carryGroups.TryGetValue(hq, out List<CommanderCarryEntry> list))
            {
                list = new List<CommanderCarryEntry>();
                carryGroups[hq] = list;
            }

            if (syncedCarryHqs.Add(hq))
            {
                hqScratch.Add(hq);
            }

            list.Add(CreateEntry(record));
        }

        // Include faction HQ keys that already had a carry list, so an emptied list clears on the client.
        foreach (FactionHQ hq in syncedCarryHqs)
        {
            if (!hqScratch.Contains(hq))
            {
                hqScratch.Add(hq);
            }
        }

        for (int i = 0; i < hqScratch.Count; i++)
        {
            FactionHQ hq = hqScratch[i];
            if (hq == null || hq.faction == null)
            {
                syncedCarryHqs.Remove(hq!);
                continue;
            }

            carryGroups.TryGetValue(hq, out List<CommanderCarryEntry>? entries);
            if (entries == null || entries.Count == 0)
            {
                if (!CommanderStateService.TryGetState(hq, out CommanderState emptyState) || emptyState.Carries.Count == 0)
                {
                    continue;
                }

                emptyState.Carries.Clear();
                emptyState.Revision++;
                CommanderStateService.NotifyChanged(hq);
                continue;
            }

            CommanderState state = CommanderStateService.StateFor(hq);
            if (CarryListsEqual(state.Carries, entries))
            {
                continue;
            }

            state.Carries.Clear();
            state.Carries.AddRange(entries);
            state.Revision++;
            CommanderStateService.NotifyChanged(hq);
        }
    }

    private static bool CarryListsEqual(List<CommanderCarryEntry> a, List<CommanderCarryEntry> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (int i = 0; i < a.Count; i++)
        {
            CommanderCarryEntry left = a[i];
            CommanderCarryEntry right = b[i];
            if (left.HaulerUnitId != right.HaulerUnitId
                || left.PayloadUnitId != right.PayloadUnitId
                || left.Mode != right.Mode
                || left.Stage != right.Stage
                || Mathf.Abs(left.Progress - right.Progress) > 0.005f
                || !string.Equals(left.PayloadName, right.PayloadName, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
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

    private sealed class CarryRecord
    {
        internal GroundVehicle Hauler = null!;
        internal GroundVehicle Payload = null!;
        internal CommanderUnitClass PayloadClass;
        internal CommanderCarryMode Mode;
        internal CommanderCarryStage Stage;
        internal bool Attached;
        internal float StageStartedAt;
        internal float StageCompleteAt;
        internal GlobalPosition UnloadSpot;
    }
}
