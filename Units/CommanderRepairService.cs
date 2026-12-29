using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>What the repairer of a unit is allowed to do (owner report after M11-K).</summary>
internal enum CommanderRepairMode : byte
{
    /// <summary>The base game's own weighting: the highest priority damaged structure in range.</summary>
    Priority = 0,

    /// <summary>The closest damaged friendly structure, instead of the base game's priority order.</summary>
    Nearest = 1,

    /// <summary>
    /// No repairing at all: the unit keeps to its orders, so a builder only builds. The base game's repair search is
    /// skipped and a running repair is dropped, otherwise a builder drives off to repair a damaged structure in the
    /// middle of a construction order (owner report: the CEV did not build).
    /// </summary>
    Off = 2,
}

/// <summary>
/// Per-unit repair targeting of the units that carry a base game <see cref="Repairer"/> (CEV, jackknife, ...). The
/// mode is a control on the command card and lives on the local machine: like the base game's repairer it only
/// matters on the server, which is where the repair search runs.
/// </summary>
internal sealed class CommanderRepairService
{
    private readonly Dictionary<uint, CommanderRepairMode> modesByUnitId = new();
    private float statusUntil;
    private string statusText = string.Empty;

    internal static CommanderRepairService? Instance { get; private set; }

    internal CommanderRepairService()
    {
        Instance = this;
    }

    internal string StatusText => Time.unscaledTime <= statusUntil ? statusText : string.Empty;

    internal bool IsRepairUnit(Unit? unit)
    {
        return GetRepairer(unit) != null;
    }

    /// <summary>The unit's repair mode, <see cref="CommanderRepairMode.Priority"/> when it was never touched.</summary>
    internal CommanderRepairMode GetMode(Unit? unit)
    {
        if (unit == null || unit.disabled)
        {
            return CommanderRepairMode.Priority;
        }

        return modesByUnitId.TryGetValue(unit.persistentID.Id, out CommanderRepairMode mode)
            ? mode
            : CommanderRepairMode.Priority;
    }

    /// <summary>True only when the unit is set to target the closest damaged structure instead of the game's order.</summary>
    internal bool ShouldUseNearestTarget(Unit? unit)
    {
        return unit != null && !unit.disabled && GetMode(unit) == CommanderRepairMode.Nearest;
    }

    /// <summary>True unless the unit was set to <see cref="CommanderRepairMode.Off"/>: only then may it repair.</summary>
    internal bool IsRepairEnabled(Unit? unit)
    {
        return GetMode(unit) != CommanderRepairMode.Off;
    }

    /// <summary>
    /// Cycles the unit's repair mode: priority -> nearest -> off -> priority. Turning repairing off drops the
    /// repair target the base game picked, so the unit stops at once and goes back to its orders.
    /// </summary>
    internal void CycleMode(Unit unit)
    {
        Repairer? repairer = GetRepairer(unit);
        if (repairer == null)
        {
            return;
        }

        CommanderRepairMode next = GetMode(unit) switch
        {
            CommanderRepairMode.Priority => CommanderRepairMode.Nearest,
            CommanderRepairMode.Nearest => CommanderRepairMode.Off,
            _ => CommanderRepairMode.Priority,
        };

        if (next == CommanderRepairMode.Priority)
        {
            modesByUnitId.Remove(unit.persistentID.Id);
        }
        else
        {
            modesByUnitId[unit.persistentID.Id] = next;
        }

        if (next == CommanderRepairMode.Off)
        {
            CommanderRepairPatches.ClearRepairTarget(repairer);
        }
        else
        {
            // The 30 s check is reset so a new mode is picked up on the next repair tick instead of waiting.
            CommanderRepairPatches.RequestImmediateSearch(repairer);
        }

        SetStatus(next switch
        {
            CommanderRepairMode.Nearest => "Repair set to the nearest damaged structure.",
            CommanderRepairMode.Off => "Repairing off: this unit only follows its orders and builds.",
            _ => "Repair set to the base game's priority.",
        });
    }

    internal void ResetSession()
    {
        modesByUnitId.Clear();
        statusText = string.Empty;
    }

    private static Repairer? GetRepairer(Unit? unit)
    {
        return unit?.GetComponentInChildren<Repairer>(true);
    }

    private void SetStatus(string text)
    {
        statusText = text;
        statusUntil = Time.unscaledTime + 6f;
    }
}
