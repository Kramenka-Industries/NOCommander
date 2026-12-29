using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Paired spawns (M15, D53, owner request: "make trailers spawn with a tractor that pulls them. make containers
/// spawn with a flatbed that transports them. This prevents them from just clogging up the spawnpoint").
///
/// <para>Pairing happens at spawn, not at production: the factory still produces the payload alone into the reserve
/// (one entry, one price), and when the payload is dispensed at a depot a hauler of the matching class is spawned
/// with it - a tractor for a trailer-like unit, a flatbed for a container-like unit. The payload is put **on the
/// hauler at once** (already towed / already carried, M17/O51: it stays visibly attached and frozen, and an UNLOAD
/// order drives the pair to the dispense destination or clear of the apron and sets it down), so the spawn point is
/// free for the next dispense.</para>
///
/// <para>The hauler definition comes from the faction's own vehicle roster first and falls back to every vehicle
/// definition loaded in the mission: a mission whose faction convoy list carries no tractor (or flatbed) must still
/// get its hauler, otherwise the payload would be spawned free again (owner report: the HLT-HEL trailer and the Sky
/// Sentry container spawned without their hauler).</para>
///
/// <para>Server only: spawning needs the host.</para>
/// </summary>
internal static class CommanderPairedSpawnService
{
    /// <summary>
    /// How far in front of the depot gate the hauler appears (owner report after the M15 play-test: spawning it
    /// beside the payload put it in the same spot as the trailer, so physics flung it away and flipped it). 36 m is
    /// past the 25 m the depot itself pushes a freshly spawned vehicle out to (<c>VehicleDepot.MoveVehicleFromDepot</c>),
    /// so the two can never collide while they are being ejected.
    /// </summary>
    private const float HaulerDepotFrontMeters = 36f;

    /// <summary>At least this far beyond the payload along the depot's exit rail, so the two never overlap.</summary>
    private const float HaulerBeyondPayloadMeters = 12f;

    /// <summary>
    /// How far along the depot's exit rail the pair is driven when no destination was given: well past the 25 m the
    /// depot ejects to, and past the staging point the hauler stops at (destination - 18 m), so the payload can be
    /// set down behind the hauler without ending up inside the depot.
    /// </summary>
    private const float ClearApronDistanceMeters = 90f;

    private static readonly List<VehicleDefinition> fleetScratch = new();
    private static VehicleDefinition[] allDefinitionsScratch = null!;

    /// <summary>
    /// Server: spawns the hauler a freshly dispensed payload needs and puts the payload on it straight away - a
    /// trailer is spawned towed, a container carried. Returns true when the payload was handed to a hauler (the
    /// caller must then not give the payload an order of its own: it no longer exists in the world until unload).
    /// Does nothing and returns false when the payload is not a trailer or container, or when no hauler definition
    /// exists for its class (the payload then stays free on the apron, as before).
    /// </summary>
    internal static bool TryPairSpawnedUnit(FactionHQ? hq, Unit? payload, GlobalPosition? destination, VehicleDepot? depot = null)
    {
        if (hq == null || payload == null || payload.disabled)
        {
            return false;
        }

        if (payload is not GroundVehicle payloadVehicle)
        {
            // A towing payload has to be a ground vehicle. Anything else (a mission-placed container object, a ship)
            // is not paired - say so once per unit so the log explains a payload that stays free.
            CommanderUnitClass otherClass = CommanderUnitClassCatalog.Classify(payload.definition as VehicleDefinition);
            if (otherClass != CommanderUnitClass.None)
            {
                CommanderPlugin.Log.LogWarning(
                    $"Commander paired spawn: {CommanderGameAccess.GetUnitLabel(payload)} is not a ground vehicle and cannot be paired with a hauler.");
            }

            return false;
        }

        CommanderUnitClass payloadClass = CommanderUnitClassCatalog.Classify(payload.definition as VehicleDefinition);
        if (payloadClass == CommanderUnitClass.None)
        {
            return false;
        }

        if (!TryResolveHaulerDefinition(payloadClass, out VehicleDefinition haulerDefinition))
        {
            CommanderPlugin.Log.LogWarning(
                $"Commander paired spawn: no {CommanderUnitClassCatalog.HaulerFamilyName(payloadClass)} definition found for the "
                + $"{CommanderGameAccess.GetUnitLabel(payload)}; it is spawned without its hauler.");
            return false;
        }

        Spawner? spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || haulerDefinition.unitPrefab == null)
        {
            return false;
        }

        Vector3 payloadPosition = payloadVehicle.transform.position;
        ComputeHaulerSpawn(depot, payloadPosition, out Vector3 localPosition, out Quaternion rotation);
        Vector3 groundPosition = localPosition;
        if (Physics.Raycast(
                localPosition + Vector3.up * 250f,
                Vector3.down,
                out RaycastHit groundHit,
                1000f,
                PhysicsLayers.StaticsMask,
                QueryTriggerInteraction.Ignore))
        {
            groundPosition = groundHit.point;
        }

        GroundVehicle? hauler = spawner.SpawnVehicle(
            haulerDefinition.unitPrefab,
            (groundPosition + Vector3.up * haulerDefinition.spawnOffset.y).ToGlobalPosition(),
            rotation,
            Vector3.zero,
            hq,
            string.Empty,
            0f,
            holdPosition: false,
            null);
        if (hauler == null)
        {
            CommanderPlugin.Log.LogWarning("Commander paired spawn: the hauler could not be spawned.");
            return false;
        }

        // Uncharged: the payload's price is the one that was paid.
        CommanderOwnershipService.Register(hq, hauler, 0f);

        GlobalPosition carryDestination = destination ?? ComputeClearApronPoint(depot, payloadPosition);
        CommanderMobileEmplacementService? emplacement = CommanderMobileEmplacementService.Instance;
        if (emplacement == null || !emplacement.AttachPayloadNow(payloadVehicle, hauler))
        {
            CommanderPlugin.Log.LogWarning(
                $"Commander paired spawn: {CommanderGameAccess.GetUnitLabel(payload)} could not be loaded on its hauler.");
            return false;
        }

        // The payload is attached from the moment it exists and an UNLOAD order drives the pair off the apron and
        // sets it down at the destination behind the depot's exit rail (M17, O51).
        uint haulerId = hauler.persistentID.Id;
        if (!CommanderOrderQueueService.TryQueueOrders(
                hq,
                new[] { haulerId },
                CommanderOrderKind.Unload,
                carryDestination,
                hasGroundDestination: true,
                default,
                hasWaterDestination: false,
                0f,
                append: false,
                0u,
                out string queueError))
        {
            CommanderPlugin.Log.LogWarning(
                $"Commander paired spawn: the unload order for {CommanderGameAccess.GetUnitLabel(payload)} could not be queued ({queueError}); it stays loaded on the hauler.");
        }

        CommanderPlugin.Log.LogInfo(
            $"Commander paired spawn: {CommanderGameAccess.GetUnitLabel(payload)} spawned on the "
            + $"{CommanderGameAccess.GetUnitLabel(hauler)} and carried to the destination.");
        return true;
    }

    /// <summary>
    /// Where the hauler appears (owner report after the M15 play-test: beside the payload it landed in the same
    /// spot as the trailer and was flung away and flipped). The hauler spawns **in front of the vehicle depot**, on
    /// the exit rail: at the depot's own gate transform plus <see cref="HaulerDepotFrontMeters"/> along the rail,
    /// or further out when the payload already sits that far along, yawed the way the depot ejects vehicles. Without
    /// a depot (a starting force spawned elsewhere) the point is a clear spot beside the payload.
    /// </summary>
    private static void ComputeHaulerSpawn(VehicleDepot? depot, Vector3 payloadPosition, out Vector3 localPosition, out Quaternion rotation)
    {
        Transform? spawnTransform = depot != null ? CommanderGameAccess.GetDepotSpawnTransform(depot) : null;
        if (spawnTransform != null)
        {
            Vector3 forward = spawnTransform.forward;
            forward.y = 0f;
            forward = forward.sqrMagnitude > 0.01f ? forward.normalized : Vector3.forward;
            float payloadAhead = Vector3.Dot(payloadPosition - spawnTransform.position, forward);
            float ahead = Mathf.Max(HaulerDepotFrontMeters, payloadAhead + HaulerBeyondPayloadMeters);
            localPosition = spawnTransform.position + forward * ahead;
            rotation = Quaternion.Euler(0f, spawnTransform.eulerAngles.y, 0f);
            return;
        }

        Vector3 side = Quaternion.Euler(0f, 0f, 0f) * Vector3.right;
        localPosition = payloadPosition + side * HaulerDepotFrontMeters;
        rotation = Quaternion.Euler(0f, 0f, 0f);
    }

    /// <summary>
    /// The carry destination of a plain dispense (no reinforce point was clicked): <see cref="ClearApronDistanceMeters"/>
    /// further out along the depot's own exit rail, which is the apron the game itself drives vehicles onto and is
    /// guaranteed drivable ground. The old "away from the map centre" direction could point into the sea or a
    /// hillside - the hauler then never arrived and the payload, removed while carried, was lost (owner report after
    /// the M15 play-test: the SLMMR-A3 SAM container never came back out of the carry).
    /// </summary>
    private static GlobalPosition ComputeClearApronPoint(VehicleDepot? depot, Vector3 payloadPosition)
    {
        Transform? spawnTransform = depot != null ? CommanderGameAccess.GetDepotSpawnTransform(depot) : null;
        if (spawnTransform != null)
        {
            Vector3 forward = spawnTransform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude > 0.01f)
            {
                forward.Normalize();
                float payloadAhead = Vector3.Dot(payloadPosition - spawnTransform.position, forward);
                float ahead = Mathf.Max(ClearApronDistanceMeters, payloadAhead + ClearApronDistanceMeters);
                Vector3 railPoint = spawnTransform.position + forward * ahead;
                if (!WaterManager.IsUnderWater(railPoint, out _))
                {
                    return railPoint.ToGlobalPosition();
                }
            }
        }

        // No depot transform (a starting force spawned elsewhere): step outward from the map centre.
        Vector3 outward = -payloadPosition;
        outward.y = 0f;
        if (outward.sqrMagnitude < 1f)
        {
            outward = Vector3.right;
        }

        return (payloadPosition + outward.normalized * ClearApronDistanceMeters).ToGlobalPosition();
    }

    /// <summary>
    /// The hauler definition for a payload class: a definition the catalog says can haul it (a tractor for trailers,
    /// a flatbed for containers), taken from the faction's convoy roster first and from **every** vehicle definition
    /// loaded in the mission when the roster carries none - a mission whose convoy list lacks the tractor must not
    /// leave its trailers spawned free (owner report after the M15 play-test).
    /// </summary>
    private static bool TryResolveHaulerDefinition(CommanderUnitClass payloadClass, out VehicleDefinition definition)
    {
        fleetScratch.Clear();
        CommanderGameAccess.CollectFactionVehicleDefinitions(fleetScratch);
        for (int i = 0; i < fleetScratch.Count; i++)
        {
            VehicleDefinition candidate = fleetScratch[i];
            if (CommanderUnitClassCatalog.CanHaul(candidate, payloadClass))
            {
                definition = candidate;
                return true;
            }
        }

        if (allDefinitionsScratch == null)
        {
            allDefinitionsScratch = Resources.FindObjectsOfTypeAll<VehicleDefinition>();
        }

        for (int i = 0; i < allDefinitionsScratch.Length; i++)
        {
            VehicleDefinition candidate = allDefinitionsScratch[i];
            if (candidate != null
                && candidate.unitPrefab != null
                && CommanderUnitClassCatalog.CanHaul(candidate, payloadClass))
            {
                definition = candidate;
                return true;
            }
        }

        definition = null!;
        return false;
    }

    /// <summary>Drops the cached definition scan (called when the scene changes).</summary>
    internal static void ResetCache()
    {
        allDefinitionsScratch = null!;
    }
}
