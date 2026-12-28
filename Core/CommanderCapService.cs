using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The three hard caps of D12 in one place, so every caller asks the same question and gets the same wording:
/// <list type="bullet">
/// <item>reserve: 20 units in total, across all definitions (D25)</item>
/// <item>field: 150 Commander-produced units alive on the field, the starting force included (D25)</item>
/// <item>buildings: 100 Commander-constructed structures (D25)</item>
/// </list>
/// Only what the Commander paid for is counted; units placed by the map, captured units and base-game AI
/// deployments are never in the registries these caps read (D25, D37). Enforcement is server-side; a refused
/// order carries a human-readable reason so the UI can show why. The counts live in <see cref="CommanderState"/>
/// and are maintained by <see cref="CommanderOwnershipService"/> and <see cref="CommanderReserveService"/>.
/// </summary>
internal static class CommanderCapService
{
    internal static int ReserveCap => Mathf.Max(0, CommanderSettings.ReserveCap);

    internal static int ActiveUnitCap => Mathf.Max(0, CommanderSettings.ActiveUnitCap);

    internal static int BuildingCap => Mathf.Max(0, CommanderSettings.BuildingCap);

    /// <summary>True when the reserve has room for <paramref name="count"/> more units.</summary>
    internal static bool CanAddToReserve(CommanderState? state, int count, out string error)
    {
        if (state == null)
        {
            error = "No Commander state.";
            return false;
        }

        if (count <= 0)
        {
            error = "Nothing to add.";
            return false;
        }

        int cap = ReserveCap;
        if (state.ReserveTotal + count > cap)
        {
            error = $"Reserve is full ({state.ReserveTotal}/{cap}).";
            return false;
        }

        error = string.Empty;
        return true;
    }

    /// <summary>True when one more Commander-produced unit may be alive on the field.</summary>
    internal static bool CanAddFieldUnit(CommanderState? state, out string error)
    {
        if (state == null)
        {
            error = "No Commander state.";
            return false;
        }

        int cap = ActiveUnitCap;
        if (state.ActiveUnitCount >= cap)
        {
            error = $"Unit limit reached ({state.ActiveUnitCount}/{cap}). Disband a unit to free a slot.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    /// <summary>True when one more Commander-constructed building may exist.</summary>
    internal static bool CanAddBuilding(CommanderState? state, out string error)
    {
        if (state == null)
        {
            error = "No Commander state.";
            return false;
        }

        int cap = BuildingCap;
        if (state.BuildingCount >= cap)
        {
            error = $"Building limit reached ({state.BuildingCount}/{cap}).";
            return false;
        }

        error = string.Empty;
        return true;
    }

    /// <summary>Short "used/cap" strings for the UI.</summary>
    internal static string Describe(CommanderState? state)
    {
        if (state == null)
        {
            return "reserve -/-  units -/-  buildings -/-";
        }

        return $"reserve {state.ReserveTotal}/{ReserveCap}"
            + $"  units {state.ActiveUnitCount}/{ActiveUnitCap}"
            + $"  buildings {state.BuildingCount}/{BuildingCap}";
    }
}
