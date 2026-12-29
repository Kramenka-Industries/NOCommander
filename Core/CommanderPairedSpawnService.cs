using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Paired spawns (M15, D53, owner request: "make trailers spawn with a tractor that pulls them. make containers
/// spawn with a flatbed that transports them. This prevents them from just clogging up the spawnpoint").
///
/// <para>Pairing happens at spawn, not at production: the factory still produces the payload alone into the reserve
/// (one entry, one price), and when the payload is dispensed at a depot a hauler of the matching class is spawned
/// with it - a tractor for a trailer-like unit, a flatbed for a container-like unit, both taken from the faction's
/// own vehicle definitions per the editable class lists (<see cref="CommanderUnitClassCatalog"/>). The hauler is
/// Commander-owned and uncharged (the payload's price is the one paid), and it is immediately given a carry job so
/// the pair drives off the depot apron and the spawn point is free for the next dispense.</para>
///
/// <para>Server only: spawning needs the host.</para>
/// </summary>
internal static class CommanderPairedSpawnService
{
    /// <summary>How far beside the payload the hauler appears, so the two do not overlap on the apron.</summary>
    private const float HaulerSpawnOffsetMeters = 14f;

    /// <summary>How far off the payload the pair is driven when no destination was given (clear of the depot).</summary>
    private const float ClearApronDistanceMeters = 45f;

    private static readonly List<VehicleDefinition> fleetScratch = new();

    /// <summary>
    /// Server: spawns the hauler a freshly dispensed payload needs and starts the carry job. Does nothing when the
    /// payload is not a trailer or container, or when no hauler definition exists for its class. The destination is
    /// the dispense point (a quick reinforce target) or a clear point beside the payload (a plain dispense, so the
    /// pair leaves the apron).
    /// </summary>
    internal static void TryPairSpawnedUnit(FactionHQ? hq, Unit? payload, GlobalPosition? destination)
    {
        if (hq == null || payload == null || payload.disabled || payload is not GroundVehicle payloadVehicle)
        {
            return;
        }

        CommanderUnitClass payloadClass = CommanderUnitClassCatalog.Classify(payload.definition as VehicleDefinition);
        if (payloadClass == CommanderUnitClass.None)
        {
            return;
        }

        if (!TryResolveHaulerDefinition(payloadClass, out VehicleDefinition haulerDefinition))
        {
            CommanderPlugin.Log.LogWarning(
                $"Commander paired spawn: no {CommanderUnitClassCatalog.HaulerFamilyName(payloadClass)} definition found for the "
                + $"{CommanderGameAccess.GetUnitLabel(payload)}.");
            return;
        }

        Spawner? spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || haulerDefinition.unitPrefab == null)
        {
            return;
        }

        Vector3 payloadPosition = payloadVehicle.transform.position;
        Vector3 side = Quaternion.Euler(0f, payloadVehicle.transform.eulerAngles.y, 0f) * Vector3.right;
        Vector3 localPosition = payloadPosition + side * HaulerSpawnOffsetMeters;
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
            payloadVehicle.transform.rotation,
            Vector3.zero,
            hq,
            string.Empty,
            0f,
            holdPosition: true,
            null);
        if (hauler == null)
        {
            CommanderPlugin.Log.LogWarning("Commander paired spawn: the hauler could not be spawned.");
            return;
        }

        // Uncharged: the payload's price is the one that was paid.
        CommanderOwnershipService.Register(hq, hauler, 0f);

        GlobalPosition carryDestination = destination ?? ComputeClearApronPoint(payloadPosition);
        CommanderMobileEmplacementService.Instance?.StartCarryJob(payloadVehicle, hauler, carryDestination);
        CommanderPlugin.Log.LogInfo(
            $"Commander paired spawn: {CommanderGameAccess.GetUnitLabel(hauler)} spawned with the "
            + $"{CommanderGameAccess.GetUnitLabel(payload)}.");
    }

    /// <summary>A point beside the payload and clear of the depot, so a plain dispense does not leave the pair parked.</summary>
    private static GlobalPosition ComputeClearApronPoint(Vector3 payloadPosition)
    {
        Vector3 direction = payloadPosition;
        direction.y = 0f;
        // Away from the map centre when that is a usable direction, otherwise along +X.
        Vector3 outward = -direction;
        if (outward.sqrMagnitude < 1f)
        {
            outward = Vector3.right;
        }

        return (payloadPosition + outward.normalized * ClearApronDistanceMeters).ToGlobalPosition();
    }

    /// <summary>
    /// The faction's own hauler definition for a payload class: a definition the catalog says can haul it (a tractor
    /// for trailers, a flatbed for containers), preferring the faction's convoy roster and falling back to the whole
    /// vehicle list.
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

        definition = null!;
        return false;
    }
}
