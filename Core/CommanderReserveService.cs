using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The Commander reserve (D25): units that were produced and are waiting to be taken out of a vehicle depot
/// (M4). One total cap of 20 units across all definitions, enforced here; the depot is only a dispenser, so
/// nothing enters the reserve except through <see cref="TryAdd"/> and nothing leaves except through
/// <see cref="TryTake"/> or a session reset.
/// The server is the only writer (D2). The counts live in <see cref="CommanderState.Reserve"/> with
/// <see cref="CommanderState.ReserveTotal"/> kept in step, so the snapshot a client renders is the same data the
/// server enforces. Independent of the base game's shared <c>FactionHQ.VehicleSupply</c> in every respect.
/// </summary>
internal static class CommanderReserveService
{
    /// <summary>How many of a definition are waiting in the reserve.</summary>
    internal static int CountOf(CommanderState? state, string key)
    {
        if (state == null || string.IsNullOrEmpty(key))
        {
            return 0;
        }

        for (int i = 0; i < state.Reserve.Count; i++)
        {
            if (string.Equals(state.Reserve[i].Definition, key, System.StringComparison.Ordinal))
            {
                return state.Reserve[i].Count;
            }
        }

        return 0;
    }

    /// <summary>Adds produced units to the reserve, refusing anything past the cap (D12, D25).</summary>
    internal static bool TryAdd(FactionHQ hq, CommanderState state, string key, int count, out string error)
    {
        float paid = state != null && CommanderGameAccess.TryResolveProducibleDefinition(key, out UnitDefinition definition)
            ? CommanderProductionRules.GetCost(definition)
            : 0f;
        return TryAdd(hq, state!, key, count, paid, out error);
    }

    /// <summary>
    /// Adds produced units to the reserve with the price actually paid per unit (D35). The price is kept on the
    /// entry so a disband after dispensing refunds half of what was really charged.
    /// </summary>
    internal static bool TryAdd(FactionHQ hq, CommanderState state, string key, int count, float paid, out string error)
    {
        if (state == null)
        {
            error = "No Commander state.";
            return false;
        }

        if (string.IsNullOrEmpty(key))
        {
            error = "Unknown unit.";
            return false;
        }

        if (!CommanderGameAccess.TryResolveProducibleDefinition(key, out _))
        {
            error = "Unknown unit.";
            return false;
        }

        if (!CommanderCapService.CanAddToReserve(state, count, out error))
        {
            return false;
        }

        for (int i = 0; i < state.Reserve.Count; i++)
        {
            if (!string.Equals(state.Reserve[i].Definition, key, System.StringComparison.Ordinal))
            {
                continue;
            }

            CommanderReserveEntry entry = state.Reserve[i];
            entry.Count += count;
            entry.Paid = Mathf.Max(0f, paid);
            state.Reserve[i] = entry;
            Commit(hq, state);
            error = string.Empty;
            return true;
        }

        if (state.Reserve.Count >= CommanderState.MaxReserveEntries)
        {
            error = "Reserve holds too many different unit types.";
            return false;
        }

        state.Reserve.Add(new CommanderReserveEntry
        {
            Definition = key,
            Count = count,
            Paid = Mathf.Max(0f, paid),
        });
        Commit(hq, state);
        error = string.Empty;
        return true;
    }

    /// <summary>Takes units out of the reserve for a depot spawn. Fails when there are not enough (D25).</summary>
    internal static bool TryTake(FactionHQ hq, CommanderState state, string key, int count, out string error)
    {
        return TryTake(hq, state, key, count, out _, out error);
    }

    /// <summary>Takes one unit out of the reserve and reports the price paid for it (D35).</summary>
    internal static bool TryTake(FactionHQ hq, CommanderState state, string key, int count, out float paid, out string error)
    {
        paid = 0f;
        if (state == null)
        {
            error = "No Commander state.";
            return false;
        }

        if (count <= 0)
        {
            error = "Nothing to take.";
            return false;
        }

        for (int i = 0; i < state.Reserve.Count; i++)
        {
            if (!string.Equals(state.Reserve[i].Definition, key, System.StringComparison.Ordinal))
            {
                continue;
            }

            CommanderReserveEntry entry = state.Reserve[i];
            if (entry.Count < count)
            {
                error = $"Only {entry.Count} of that unit left in the reserve.";
                return false;
            }

            paid = Mathf.Max(0f, entry.Paid);
            entry.Count -= count;
            if (entry.Count <= 0)
            {
                state.Reserve.RemoveAt(i);
            }
            else
            {
                state.Reserve[i] = entry;
            }

            Commit(hq, state);
            error = string.Empty;
            return true;
        }

        error = "That unit is not in the reserve.";
        return false;
    }

    /// <summary>Empties the reserve. Only used by the session reset and the temporary M3 debug harness.</summary>
    internal static void Clear(FactionHQ hq, CommanderState state)
    {
        if (state == null || state.Reserve.Count == 0)
        {
            return;
        }

        state.Reserve.Clear();
        Commit(hq, state);
    }

    /// <summary>Key of the first definition still in the reserve, or null. For the temporary debug harness.</summary>
    internal static string? FirstKey(CommanderState? state)
    {
        return state != null && state.Reserve.Count > 0 ? state.Reserve[0].Definition : null;
    }

    private static void Commit(FactionHQ hq, CommanderState state)
    {
        state.ReserveTotal = 0;
        for (int i = 0; i < state.Reserve.Count; i++)
        {
            state.ReserveTotal += state.Reserve[i].Count;
        }

        state.Revision++;
        CommanderStateService.NotifyChanged(hq);
    }
}
