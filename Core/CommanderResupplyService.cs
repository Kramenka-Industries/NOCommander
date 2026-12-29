using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>Who the automatic ammunition resupply (ammo-truck dispatch) of the base game serves (M8, D8).</summary>
internal enum CommanderResupplyMode : byte
{
    /// <summary>Base game: every friendly ground unit that requests rearm gets an ammo truck (D8, unchanged default).</summary>
    AllUnits = 0,

    /// <summary>Only units the Commander paid for get an automatic ammo truck; other friendly units are left to the
    /// base game's own proximity rearm (drive a truck next to them).</summary>
    CommanderUnits = 1,

    /// <summary>
    /// No automatic dispatch at all: the player supplies manually - bring an ammo truck next to a unit, or park the
    /// unit next to an ammunition depot, munitions bunker or a truck that was driven there by hand. The base game's
    /// proximity rearm (RearmMissionController.TryGetRearmer inside Rearmer.Range) is untouched and still works.
    /// </summary>
    Off = 2,
}

/// <summary>
/// Ground logistics resupply policy (M8, D8): a three-state switch like the repair mode, faction-wide. The base
/// game's <see cref="RearmMissionController"/> automatically dispatches an available ammo truck (<c>RearmVehicleAI</c>
/// with a <c>Rearmer</c>) to every unit that asks for rearm (<c>Unit.RequestRearm</c> when a weapon station drops
/// below <c>RequestRearmLevel</c>). This policy decides which units that automatic dispatch serves; it does not
/// change the proximity rearm path, which is the "manual" supply (a unit standing next to a Rearmer is refilled on
/// its own every few seconds).
/// </summary>
internal static class CommanderResupplyService
{
    /// <summary>Session policy; resets to <see cref="CommanderResupplyMode.AllUnits"/> on every scene change.</summary>
    internal static CommanderResupplyMode Mode { get; private set; } = CommanderResupplyMode.AllUnits;

    /// <summary>Cycles the policy: ALL -> COMMANDER -> OFF -> ALL (like the repair cell).</summary>
    internal static void CycleMode()
    {
        Mode = Mode switch
        {
            CommanderResupplyMode.AllUnits => CommanderResupplyMode.CommanderUnits,
            CommanderResupplyMode.CommanderUnits => CommanderResupplyMode.Off,
            _ => CommanderResupplyMode.AllUnits,
        };
    }

    /// <summary>True when the unit carries a base-game <see cref="Rearmer"/> (an ammo truck, ammo dump or munitions
    /// bunker) - the units the resupply switch is shown for on the command card.</summary>
    internal static bool IsLogisticsUnit(Unit? unit)
    {
        return unit != null && unit.GetComponentInChildren<Rearmer>(true) != null;
    }

    /// <summary>
    /// Whether the base game's automatic rearm mission for this requester may be created and dispatched under the
    /// current policy. Non-ground units (ships, aircraft) are left to the base game in every mode: the Commander's
    /// remit is ground logistics only (D8).
    /// </summary>
    internal static bool AllowsAutomaticResupply(Unit? requester)
    {
        if (requester == null || requester is not GroundVehicle)
        {
            return true;
        }

        switch (Mode)
        {
            case CommanderResupplyMode.AllUnits:
                return true;

            case CommanderResupplyMode.CommanderUnits:
                return CommanderOwnershipService.TryGetOwner(requester.persistentID.Id, out _);

            default:
                return false;
        }
    }

    internal static void ResetSession()
    {
        Mode = CommanderResupplyMode.AllUnits;
    }
}
