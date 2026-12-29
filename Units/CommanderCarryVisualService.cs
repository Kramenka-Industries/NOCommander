using System.Collections.Generic;
using NuclearOption.NetworkTransforms;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Keeps a transported payload visible on its hauler on every peer (M17, O51): a trailer rides behind the tractor
/// on the ground and a container rides on top of the flatbed. While attached the payload's colliders are disabled
/// and its rigidbody is frozen and moved by this service, so it can never intersect the hauler or be thrown around
/// by the physics engine. The attachment layout comes from the two unit definitions and their local renderer
/// bounds, so the host and every client place the payload identically from the same synced carry entry.
/// </summary>
internal static class CommanderCarryVisualService
{
    /// <summary>Clear gap between the tractor rear and the trailer front, in metres.</summary>
    private const float TrailerGapMeters = 2f;

    /// <summary>Small visual clearance between the flatbed deck and the bottom of the container.</summary>
    private const float ContainerDeckClearanceMeters = 0.15f;

    private sealed class FrozenPayload
    {
        internal GroundVehicle Payload = null!;
        internal Rigidbody? Body;
        internal bool WasKinematic;
        internal bool WasGravity;
        internal RigidbodyConstraints Constraints;
        internal Collider[] Colliders = System.Array.Empty<Collider>();
        internal bool[] ColliderEnabled = System.Array.Empty<bool>();
        internal uint HaulerUnitId;
        internal CommanderCarryMode Mode;
        internal float Separation;
        internal Vector3 ContainerOffset;
        internal GroundVehicleNetworkTransform? NetworkTransform;
        internal bool NetworkTransformWasEnabled;
    }

    private static readonly Dictionary<uint, FrozenPayload> frozenByPayload = new();
    private static readonly List<uint> staleScratch = new();
    private static readonly List<CommanderCarryEntry> serverEntryScratch = new();
    private static readonly HashSet<uint> activeScratch = new();

    /// <summary>True while this payload is frozen and attached to a hauler by the visual service.</summary>
    internal static bool IsAttached(uint payloadUnitId)
    {
        return payloadUnitId != 0u && frozenByPayload.ContainsKey(payloadUnitId);
    }

    /// <summary>Per-frame driver: reads the active carries (server records or the synced client list) and places
    /// each attached payload, freezing and unfreezing payloads as carries start and end.</summary>
    internal static void Tick()
    {
        activeScratch.Clear();
        List<CommanderCarryEntry>? clientEntries = null;

        if (CommanderStateService.IsServer)
        {
            serverEntryScratch.Clear();
            CommanderMobileEmplacementService.Instance?.CopyAttachedCarries(serverEntryScratch);
        }
        else
        {
            clientEntries = CommanderStateService.LocalState?.Carries;
        }

        int count = CommanderStateService.IsServer ? serverEntryScratch.Count : (clientEntries != null ? clientEntries.Count : 0);
        for (int i = 0; i < count; i++)
        {
            CommanderCarryEntry entry = CommanderStateService.IsServer ? serverEntryScratch[i] : clientEntries![i];
            if (entry.Stage != (byte)CommanderCarryStage.Carried && entry.Stage != (byte)CommanderCarryStage.Unloading)
            {
                continue;
            }

            if (entry.HaulerUnitId == 0u
                || entry.PayloadUnitId == 0u
                || !new PersistentID { Id = entry.HaulerUnitId }.TryGetUnit(out Unit haulerUnit)
                || haulerUnit is not GroundVehicle hauler
                || hauler == null
                || hauler.disabled
                || !new PersistentID { Id = entry.PayloadUnitId }.TryGetUnit(out Unit payloadUnit)
                || payloadUnit is not GroundVehicle payload
                || payload == null
                || payload.disabled)
            {
                continue;
            }

            CommanderCarryMode mode = entry.Mode == (byte)CommanderCarryMode.Container
                ? CommanderCarryMode.Container
                : CommanderCarryMode.Trailer;

            FrozenPayload state = EnsureFrozen(payload, hauler, mode);
            PositionAttached(state, payload, hauler);
            activeScratch.Add(entry.PayloadUnitId);
        }

        if (frozenByPayload.Count == 0)
        {
            return;
        }

        staleScratch.Clear();
        foreach (KeyValuePair<uint, FrozenPayload> pair in frozenByPayload)
        {
            GroundVehicle? payload = pair.Value.Payload;
            if (payload == null
                || payload.disabled
                || !activeScratch.Contains(pair.Key))
            {
                staleScratch.Add(pair.Key);
            }
        }

        for (int i = 0; i < staleScratch.Count; i++)
        {
            uint payloadId = staleScratch[i];
            if (frozenByPayload.TryGetValue(payloadId, out FrozenPayload state))
            {
                Restore(state);
                frozenByPayload.Remove(payloadId);
            }
        }
    }

    private static FrozenPayload EnsureFrozen(GroundVehicle payload, GroundVehicle hauler, CommanderCarryMode mode)
    {
        uint payloadId = payload.persistentID.Id;
        if (frozenByPayload.TryGetValue(payloadId, out FrozenPayload existing))
        {
            if (existing.HaulerUnitId != hauler.persistentID.Id || existing.Mode != mode)
            {
                existing.HaulerUnitId = hauler.persistentID.Id;
                existing.Mode = mode;
                ComputeLayout(hauler, payload, mode, out existing.Separation, out existing.ContainerOffset);
            }

            return existing;
        }

        Rigidbody? body = payload.rb;
        Collider[] colliders = payload.GetComponentsInChildren<Collider>(true);
        bool[] enabled = new bool[colliders.Length];
        for (int i = 0; i < colliders.Length; i++)
        {
            enabled[i] = colliders[i] != null && colliders[i].enabled;
            if (colliders[i] != null)
            {
                colliders[i].enabled = false;
            }
        }

        var state = new FrozenPayload
        {
            Payload = payload,
            Body = body,
            WasKinematic = body != null && body.isKinematic,
            WasGravity = body == null || body.useGravity,
            Constraints = body != null ? body.constraints : RigidbodyConstraints.None,
            Colliders = colliders,
            ColliderEnabled = enabled,
            HaulerUnitId = hauler.persistentID.Id,
            Mode = mode,
        };

        if (body != null)
        {
            body.isKinematic = true;
            body.useGravity = false;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }

        if (!CommanderStateService.IsServer)
        {
            // On a client the remote transform sync would fight this service's placement; park it while attached.
            GroundVehicleNetworkTransform networkTransform = payload.GetComponentInChildren<GroundVehicleNetworkTransform>(true);
            if (networkTransform != null)
            {
                state.NetworkTransform = networkTransform;
                state.NetworkTransformWasEnabled = networkTransform.enabled;
                networkTransform.enabled = false;
            }
        }

        ComputeLayout(hauler, payload, mode, out state.Separation, out state.ContainerOffset);
        frozenByPayload[payloadId] = state;
        return state;
    }

    private static void Restore(FrozenPayload state)
    {
        GroundVehicle? payload = state.Payload;
        if (payload != null)
        {
            for (int i = 0; i < state.Colliders.Length; i++)
            {
                Collider collider = state.Colliders[i];
                if (collider != null && i < state.ColliderEnabled.Length)
                {
                    collider.enabled = state.ColliderEnabled[i];
                }
            }
        }

        if (state.NetworkTransform != null)
        {
            state.NetworkTransform.enabled = state.NetworkTransformWasEnabled;
        }

        Rigidbody? body = state.Body;
        if (body != null)
        {
            body.constraints = state.Constraints;
            body.useGravity = state.WasGravity;
            body.isKinematic = state.WasKinematic;
            if (!state.WasKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
        }
    }

    private static void PositionAttached(FrozenPayload state, GroundVehicle payload, GroundVehicle hauler)
    {
        float haulerYaw = hauler.transform.eulerAngles.y;
        Quaternion yawRotation = Quaternion.Euler(0f, haulerYaw, 0f);
        if (state.Mode == CommanderCarryMode.Container)
        {
            Vector3 target = hauler.transform.position + yawRotation * state.ContainerOffset;
            ApplyPose(payload, target, yawRotation);
            return;
        }

        Vector3 forward = yawRotation * Vector3.forward;
        float haulerGroundY = hauler.transform.position.y - (hauler.definition != null ? hauler.definition.spawnOffset.y : 0f);
        float payloadGroundY = haulerGroundY + (payload.definition != null ? payload.definition.spawnOffset.y : 0f);
        Vector3 trailerPosition = hauler.transform.position - forward * state.Separation;
        trailerPosition.y = payloadGroundY;
        if (Physics.Raycast(
            new Vector3(trailerPosition.x, hauler.transform.position.y + 250f, trailerPosition.z),
            Vector3.down,
            out RaycastHit groundHit,
            1000f,
            PhysicsLayers.StaticsMask,
            QueryTriggerInteraction.Ignore))
        {
            trailerPosition.y = groundHit.point.y + (payload.definition != null ? payload.definition.spawnOffset.y : 0f);
        }

        ApplyPose(payload, trailerPosition, yawRotation);
    }

    private static void ApplyPose(GroundVehicle payload, Vector3 position, Quaternion rotation)
    {
        payload.transform.SetPositionAndRotation(position, rotation);
        Rigidbody? body = payload.rb;
        if (body != null)
        {
            body.position = position;
            body.rotation = rotation;
        }
    }

    /// <summary>Sets the final resting pose of a payload before its carry entry is removed (server unload step).</summary>
    internal static void PlacePayloadBeforeRelease(GroundVehicle payload, Vector3 position, Quaternion rotation)
    {
        if (payload == null)
        {
            return;
        }

        ApplyPose(payload, position, rotation);
    }

    /// <summary>The separation the same layout uses between a hauler pivot and its trailer pivot, in metres.</summary>
    internal static float ComputeSeparation(GroundVehicle hauler, GroundVehicle payload)
    {
        return ComputeLayout(hauler, payload, CommanderCarryMode.Trailer, out float separation, out _)
            ? separation
            : Mathf.Max(6f, (hauler.definition != null ? hauler.definition.length : 4f) * 0.5f
                + (payload.definition != null ? payload.definition.length : 4f) * 0.5f + 4f);
    }

    /// <summary>The drop point behind a hauler where a trailer would sit, used when a carry is cancelled or timed out.</summary>
    internal static Vector3 BehindHauler(GroundVehicle hauler, GroundVehicle payload)
    {
        float separation = ComputeSeparation(hauler, payload);
        Vector3 forward = hauler.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.001f)
        {
            forward = Quaternion.Euler(0f, hauler.transform.eulerAngles.y, 0f) * Vector3.forward;
        }

        forward.Normalize();
        Vector3 point = hauler.transform.position - forward * separation;
        float groundY = hauler.transform.position.y - (hauler.definition != null ? hauler.definition.spawnOffset.y : 0f);
        point.y = groundY + (payload.definition != null ? payload.definition.spawnOffset.y : 0f);
        return point;
    }

    private static bool ComputeLayout(
        GroundVehicle hauler,
        GroundVehicle payload,
        CommanderCarryMode mode,
        out float separation,
        out Vector3 containerOffset)
    {
        separation = 8f;
        containerOffset = new Vector3(0f, 2f, 0f);
        bool hasHaulerBounds = TryGetLocalBounds(hauler, out Bounds haulerBounds);
        bool hasPayloadBounds = TryGetLocalBounds(payload, out Bounds payloadBounds);

        UnitDefinition? haulerDefinition = hauler.definition;
        UnitDefinition? payloadDefinition = payload.definition;
        float haulerLength = haulerDefinition != null ? Mathf.Max(haulerDefinition.length, 4f) : 4f;
        float payloadLength = payloadDefinition != null ? Mathf.Max(payloadDefinition.length, 4f) : 4f;

        if (hasHaulerBounds && hasPayloadBounds)
        {
            // Distance between the two pivots so the payload's front clears the hauler's rear by the margin.
            separation = Mathf.Max(4f, payloadBounds.max.z - haulerBounds.min.z + TrailerGapMeters);
        }
        else
        {
            separation = haulerLength * 0.5f + payloadLength * 0.5f + TrailerGapMeters + 2f;
        }

        if (mode != CommanderCarryMode.Container)
        {
            return true;
        }

        float haulerHeight = haulerDefinition != null ? Mathf.Max(haulerDefinition.height, 1.5f) : 2.5f;
        float deckHeight = haulerHeight * 0.5f;
        float deckCenterZ = -haulerLength * 0.1f;
        if (hasHaulerBounds)
        {
            deckHeight = Mathf.Clamp(deckHeight, 0.6f, Mathf.Max(0.6f, haulerBounds.max.y));
            deckCenterZ = Mathf.Clamp(deckCenterZ, haulerBounds.min.z, haulerBounds.max.z);
        }

        Vector3 haulerDeckLocal = new(0f, deckHeight, deckCenterZ);
        if (hasPayloadBounds)
        {
            containerOffset = new Vector3(
                haulerDeckLocal.x - payloadBounds.center.x,
                haulerDeckLocal.y + ContainerDeckClearanceMeters - payloadBounds.min.y,
                haulerDeckLocal.z - payloadBounds.center.z);
        }
        else
        {
            float payloadHeight = payloadDefinition != null ? Mathf.Max(payloadDefinition.height, 1.5f) : 2f;
            containerOffset = new Vector3(0f, deckHeight + ContainerDeckClearanceMeters + payloadHeight * 0.5f, deckCenterZ);
        }

        return true;
    }

    /// <summary>
    /// Bounding box of a unit's renderers in the unit's own local space, independent of its current yaw, so the
    /// same two prefabs always produce the same trailer separation and container deck offset.
    /// </summary>
    private static bool TryGetLocalBounds(Unit unit, out Bounds localBounds)
    {
        localBounds = default;
        Renderer[] renderers = unit.GetComponentsInChildren<Renderer>(true);
        bool hasBounds = false;
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null)
            {
                continue;
            }

            Bounds rendererBounds = renderer.localBounds;
            if (rendererBounds.size.sqrMagnitude <= 0.0001f)
            {
                continue;
            }

            Vector3 center = rendererBounds.center;
            Vector3 extents = rendererBounds.extents;
            for (int cornerIndex = 0; cornerIndex < 8; cornerIndex++)
            {
                Vector3 corner = center + new Vector3(
                    (cornerIndex & 1) == 0 ? -extents.x : extents.x,
                    (cornerIndex & 2) == 0 ? -extents.y : extents.y,
                    (cornerIndex & 4) == 0 ? -extents.z : extents.z);
                Vector3 localPoint = unit.transform.InverseTransformPoint(renderer.transform.TransformPoint(corner));
                if (!hasBounds)
                {
                    localBounds = new Bounds(localPoint, Vector3.zero);
                    hasBounds = true;
                }
                else
                {
                    localBounds.Encapsulate(localPoint);
                }
            }
        }

        if (hasBounds)
        {
            return true;
        }

        if (unit.definition == null)
        {
            return false;
        }

        UnitDefinition definition = unit.definition;
        Vector3 size = new(
            Mathf.Max(definition.width, 1f),
            Mathf.Max(definition.height, 1f),
            Mathf.Max(definition.length, 1f));
        localBounds = new Bounds(new Vector3(0f, size.y * 0.5f, 0f), size);
        return true;
    }

    internal static void ResetSession()
    {
        foreach (KeyValuePair<uint, FrozenPayload> pair in frozenByPayload)
        {
            Restore(pair.Value);
        }

        frozenByPayload.Clear();
        staleScratch.Clear();
        serverEntryScratch.Clear();
        activeScratch.Clear();
    }
}
