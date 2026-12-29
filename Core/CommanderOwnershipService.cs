using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Server-side registry of what the Commander paid for: the units whose kills pay the Commander wallet (D5) and,
/// together with the buildings, the only things counted against the caps (D25). Units the map placed, captured
/// units and base-game AI deployments are never registered here, which is exactly what keeps them out of kill
/// income and out of the caps (D25, D37).
/// The synced copy lives in <see cref="CommanderState.OwnedUnits"/> and <see cref="CommanderState.OwnedBuildings"/>;
/// this class owns the fast id-to-faction lookups the kill hook and the cap checks need, keeps the synced counters
/// in step, and prunes registrations whose unit no longer exists.
/// </summary>
internal static class CommanderOwnershipService
{
    private const float PruneIntervalSeconds = 2f;
    private const float PendingRetryIntervalSeconds = 0.25f;

    private sealed class PendingRegistration
    {
        internal FactionHQ? Hq;
        internal Unit? Unit;
        internal float Paid;
    }

    private static readonly Dictionary<uint, FactionHQ> ownerByUnitId = new();
    private static readonly Dictionary<uint, FactionHQ> ownerByBuildingId = new();
    private static readonly List<uint> deadScratch = new();
    private static readonly List<PendingRegistration> pendingRegistrations = new();
    private static readonly List<PendingRegistration> pendingBuildingRegistrations = new();
    private static float nextPruneAt;
    private static float nextPendingRetryAt;

    /// <summary>True when at least one Commander unit exists; the kill hook skips all work when it is false.</summary>
    internal static bool HasAny => ownerByUnitId.Count > 0;

    /// <summary>
    /// Registers a freshly spawned Commander unit so its kills pay the Commander and it uses a field-cap slot.
    /// Returns false when the field cap is already reached, so the caller can refuse the spawn instead of letting
    /// a unit exist without a slot.
    /// </summary>
    internal static bool TryRegister(FactionHQ hq, Unit unit, float paid)
    {
        if (hq == null || unit == null || unit.disabled)
        {
            return false;
        }

        uint unitId = unit.persistentID.Id;
        if (unitId == 0u)
        {
            return false;
        }

        if (!CommanderStateService.TryGetState(hq, out CommanderState state))
        {
            return false;
        }

        if (IsRegisteredUnit(state, unitId))
        {
            return true;
        }

        if (state.OwnedUnits.Count >= CommanderState.MaxOwnedUnits)
        {
            return false;
        }

        if (!CommanderCapService.CanAddFieldUnit(state, out _))
        {
            return false;
        }

        state.OwnedUnits.Add(new CommanderOwnedUnitEntry
        {
            UnitId = unitId,
            Definition = CommanderGameAccess.GetDefinitionKey(unit.definition),
            Paid = paid,
        });
        ownerByUnitId[unitId] = hq;
        SyncCounters(state);
        state.Revision++;
        CommanderStateService.NotifyChanged(hq);
        return true;
    }

    /// <summary>
    /// Registers a spawned unit and, if its network persistent id is not assigned yet (or the state is not ready),
    /// retries every quarter second until it is. A freshly spawned unit (notably larger network prefabs like the
    /// T9K41 Boltstrike) can briefly show an id of 0 right after the depot spawns it; dropping the registration
    /// there left the unit permanently blue instead of purple (owner bug).
    /// </summary>
    internal static void Register(FactionHQ hq, Unit unit, float paid)
    {
        if (TryRegister(hq, unit, paid))
        {
            return;
        }

        if (hq == null || unit == null)
        {
            return;
        }

        for (int i = 0; i < pendingRegistrations.Count; i++)
        {
            if (ReferenceEquals(pendingRegistrations[i].Unit, unit))
            {
                return;
            }
        }

        pendingRegistrations.Add(new PendingRegistration
        {
            Hq = hq,
            Unit = unit,
            Paid = paid,
        });
        nextPendingRetryAt = 0f;
    }

    private static void ProcessPendingRegistrations()
    {
        if ((pendingRegistrations.Count == 0 && pendingBuildingRegistrations.Count == 0)
            || Time.unscaledTime < nextPendingRetryAt)
        {
            return;
        }

        nextPendingRetryAt = Time.unscaledTime + PendingRetryIntervalSeconds;
        for (int i = pendingRegistrations.Count - 1; i >= 0; i--)
        {
            PendingRegistration pending = pendingRegistrations[i];
            if (pending.Hq == null || pending.Unit == null)
            {
                pendingRegistrations.RemoveAt(i);
                continue;
            }

            if (pending.Unit.disabled)
            {
                continue;
            }

            if (TryRegister(pending.Hq, pending.Unit, pending.Paid))
            {
                pendingRegistrations.RemoveAt(i);
            }
        }

        for (int i = pendingBuildingRegistrations.Count - 1; i >= 0; i--)
        {
            PendingRegistration pending = pendingBuildingRegistrations[i];
            if (pending.Hq == null || pending.Unit == null)
            {
                pendingBuildingRegistrations.RemoveAt(i);
                continue;
            }

            if (pending.Unit.disabled)
            {
                continue;
            }

            if (TryRegisterBuilding(pending.Hq, pending.Unit, pending.Paid))
            {
                pendingBuildingRegistrations.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// Queues a building registration when its network id or state is not ready yet (a freshly spawned emplacement
    /// can expose persistentID.Id 0 for a frame or two), retrying like a unit registration.
    /// </summary>
    internal static void RegisterBuilding(FactionHQ hq, Unit building, float paid)
    {
        if (TryRegisterBuilding(hq, building, paid) || hq == null || building == null)
        {
            return;
        }

        for (int i = 0; i < pendingBuildingRegistrations.Count; i++)
        {
            if (ReferenceEquals(pendingBuildingRegistrations[i].Unit, building))
            {
                return;
            }
        }

        pendingBuildingRegistrations.Add(new PendingRegistration
        {
            Hq = hq,
            Unit = building,
            Paid = paid,
        });
        nextPendingRetryAt = 0f;
    }

    /// <summary>True while a freshly spawned unit/building is waiting for its persistent id to become visible.</summary>
    internal static bool IsPendingOwned(Unit? unit)
    {
        if (unit == null)
        {
            return false;
        }

        for (int i = 0; i < pendingRegistrations.Count; i++)
        {
            if (ReferenceEquals(pendingRegistrations[i].Unit, unit))
            {
                return true;
            }
        }

        for (int i = 0; i < pendingBuildingRegistrations.Count; i++)
        {
            if (ReferenceEquals(pendingBuildingRegistrations[i].Unit, unit))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The faction that paid for a unit, or false when the unit is not the Commander's (D5).</summary>
    internal static bool TryGetOwner(uint unitId, out FactionHQ hq)
    {
        if (unitId != 0u && ownerByUnitId.TryGetValue(unitId, out FactionHQ owner))
        {
            hq = owner;
            return true;
        }

        hq = null!;
        return false;
    }

    /// <summary>
    /// The price the Commander paid for an owned unit (D35), read from the synced owned list; false when it is not
    /// tracked. Used when a carried payload is restored: the restored unit gets the same registration and price
    /// back, so it stays the Commander's (M15 revision).
    /// </summary>
    internal static bool TryGetPaid(uint unitId, out float paid)
    {
        paid = 0f;
        FactionHQ? hq = CommanderGameAccess.GetLocalHq();
        if (unitId == 0u || hq == null || !CommanderStateService.TryGetState(hq, out CommanderState state))
        {
            return false;
        }

        for (int i = 0; i < state.OwnedUnits.Count; i++)
        {
            if (state.OwnedUnits[i].UnitId == unitId)
            {
                paid = state.OwnedUnits[i].Paid;
                return true;
            }
        }

        return false;
    }

    /// <summary>The faction that paid for a building, or false when it is not a Commander building.</summary>
    internal static bool TryGetBuildingOwner(uint buildingId, out FactionHQ hq)
    {
        if (buildingId != 0u && ownerByBuildingId.TryGetValue(buildingId, out FactionHQ owner))
        {
            hq = owner;
            return true;
        }

        hq = null!;
        return false;
    }

    /// <summary>
    /// Copies the ids of every unit the Commander owns on this server, for the services that have to police owned
    /// units by type (the artillery ownership rule, M11-J). It reads the authoritative server registry, not the
    /// synced snapshot.
    /// </summary>
    internal static void CopyOwnedUnitIds(List<uint> into)
    {
        into.Clear();
        into.AddRange(ownerByUnitId.Keys);
    }

    /// <summary>Drops a unit from the registry. Returns false when it was not a Commander unit.</summary>
    internal static bool Unregister(uint unitId)
    {
        if (unitId == 0u || !ownerByUnitId.TryGetValue(unitId, out FactionHQ hq))
        {
            return false;
        }

        ownerByUnitId.Remove(unitId);
        if (CommanderStateService.TryGetState(hq, out CommanderState state))
        {
            for (int i = state.OwnedUnits.Count - 1; i >= 0; i--)
            {
                if (state.OwnedUnits[i].UnitId == unitId)
                {
                    state.OwnedUnits.RemoveAt(i);
                    break;
                }
            }

            SyncCounters(state);
            state.Revision++;
            CommanderStateService.NotifyChanged(hq);
        }

        return true;
    }

    /// <summary>
    /// Registers a building the Commander constructed (D11, D25). Refused when the building cap is reached, so the
    /// construction order can be rejected before anything is placed.
    /// </summary>
    internal static bool TryRegisterBuilding(FactionHQ hq, Unit building, float paid)
    {
        if (hq == null || building == null || building.disabled)
        {
            return false;
        }

        uint buildingId = building.persistentID.Id;
        if (buildingId == 0u)
        {
            return false;
        }

        if (!CommanderStateService.TryGetState(hq, out CommanderState state))
        {
            return false;
        }

        for (int i = 0; i < state.OwnedBuildings.Count; i++)
        {
            if (state.OwnedBuildings[i].BuildingId == buildingId)
            {
                return true;
            }
        }

        if (state.OwnedBuildings.Count >= CommanderState.MaxOwnedBuildings)
        {
            return false;
        }

        if (!CommanderCapService.CanAddBuilding(state, out _))
        {
            return false;
        }

        state.OwnedBuildings.Add(new CommanderOwnedBuildingEntry
        {
            BuildingId = buildingId,
            Definition = CommanderGameAccess.GetDefinitionKey(building.definition),
            Paid = paid,
        });
        ownerByBuildingId[buildingId] = hq;
        SyncCounters(state);
        state.Revision++;
        CommanderStateService.NotifyChanged(hq);
        return true;
    }

    /// <summary>Drops a building from the registry. Returns false when it was not a Commander building.</summary>
    internal static bool UnregisterBuilding(uint buildingId)
    {
        if (buildingId == 0u || !ownerByBuildingId.TryGetValue(buildingId, out FactionHQ hq))
        {
            return false;
        }

        ownerByBuildingId.Remove(buildingId);
        CommanderProductionService.Forget(hq, buildingId);
        if (CommanderStateService.TryGetState(hq, out CommanderState state))
        {
            for (int i = state.OwnedBuildings.Count - 1; i >= 0; i--)
            {
                if (state.OwnedBuildings[i].BuildingId == buildingId)
                {
                    state.OwnedBuildings.RemoveAt(i);
                    break;
                }
            }

            SyncCounters(state);
            state.Revision++;
            CommanderStateService.NotifyChanged(hq);
        }

        return true;
    }

    /// <summary>Retries pending registrations and sweeps units/buildings that died without going through a hook.</summary>
    internal static void Tick()
    {
        ProcessPendingRegistrations();
        if (Time.unscaledTime < nextPruneAt)
        {
            return;
        }

        nextPruneAt = Time.unscaledTime + PruneIntervalSeconds;

        if (ownerByUnitId.Count > 0)
        {
            deadScratch.Clear();
            foreach (KeyValuePair<uint, FactionHQ> entry in ownerByUnitId)
            {
                if (!IsAlive(entry.Key))
                {
                    deadScratch.Add(entry.Key);
                }
            }

            for (int i = 0; i < deadScratch.Count; i++)
            {
                Unregister(deadScratch[i]);
            }
        }

        if (ownerByBuildingId.Count > 0)
        {
            deadScratch.Clear();
            foreach (KeyValuePair<uint, FactionHQ> entry in ownerByBuildingId)
            {
                if (!IsAlive(entry.Key))
                {
                    deadScratch.Add(entry.Key);
                }
            }

            for (int i = 0; i < deadScratch.Count; i++)
            {
                UnregisterBuilding(deadScratch[i]);
            }
        }
    }

    internal static void ResetSession()
    {
        ownerByUnitId.Clear();
        ownerByBuildingId.Clear();
        pendingRegistrations.Clear();
        pendingBuildingRegistrations.Clear();
        deadScratch.Clear();
        nextPruneAt = 0f;
        nextPendingRetryAt = 0f;
    }

    private static bool IsRegisteredUnit(CommanderState state, uint unitId)
    {
        for (int i = 0; i < state.OwnedUnits.Count; i++)
        {
            if (state.OwnedUnits[i].UnitId == unitId)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsAlive(uint unitId)
    {
        return new PersistentID { Id = unitId }.TryGetUnit(out Unit unit) && unit != null && !unit.disabled;
    }

    /// <summary>Keeps the synced counters honest: the registries are the single source for the caps (D25).</summary>
    private static void SyncCounters(CommanderState state)
    {
        state.ActiveUnitCount = state.OwnedUnits.Count;
        state.BuildingCount = state.OwnedBuildings.Count;
    }
}
