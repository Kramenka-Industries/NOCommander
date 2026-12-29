using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The Commander wallet (D1): the starting grant (D4), the periodic payout on the base game's income cadence, and
/// the single place cash moves. The wallet is the faction's, so once the economy has started it keeps running
/// when the claimant leaves and the role is re-claimed later (D23).
/// The payout mirrors the base game's per-player share without touching faction funds: the base distributes
/// <c>0.5 * (regularIncome + excess)</c> per player every 30 s, where <c>excess</c> drains surplus faction money
/// and <c>bonusIncome</c> is private to <see cref="FactionHQ"/>. The Commander takes the <c>regularIncome</c> half
/// only - he neither drains nor reads faction funds - scaled by a tunable multiplier.
/// Server only.
/// </summary>
internal static class CommanderEconomyService
{
    private sealed class Clock
    {
        internal bool Started;
        internal float NextIncomeAt;
    }

    private static readonly Dictionary<FactionHQ, Clock> clocks = new();
    private static readonly List<FactionHQ> hqScratch = new();
    private static float tickInterval = 0.5f;
    private static float nextTickAt;

    /// <summary>Starts the faction's Commander economy the first time its role is claimed: grant, then payouts.</summary>
    internal static void EnsureStarted(FactionHQ hq, CommanderState state)
    {
        if (hq == null || state == null)
        {
            return;
        }

        if (clocks.TryGetValue(hq, out Clock clock) && clock.Started)
        {
            return;
        }

        clock = new Clock { Started = true, NextIncomeAt = Time.unscaledTime + IncomeIntervalSeconds };
        clocks[hq] = clock;

        float grant = Mathf.Max(0f, CommanderSettings.StartingCash);
        if (grant > 0f)
        {
            Credit(hq, state, grant, "start grant");
        }

        SeedStartingReserve(hq, state);
        CommanderNavalService.EnsureSeaSpawnPoint(hq, out _);
    }

    /// <summary>
    /// Temporary test-build seed: puts the configured <see cref="CommanderSettings.StartingReserve"/> entries into
    /// the reserve at the first claim so the reinforce panel and naval launch can be exercised immediately.
    /// </summary>
    private static void SeedStartingReserve(FactionHQ hq, CommanderState state)
    {
        string configured = CommanderSettings.StartingReserve;
        if (string.IsNullOrWhiteSpace(configured))
        {
            return;
        }

        string[] parts = configured.Split(',');
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i].Trim();
            if (part.Length == 0)
            {
                continue;
            }

            string key = part;
            int count = 1;
            int separator = part.IndexOf(':');
            if (separator > 0)
            {
                key = part.Substring(0, separator).Trim();
                int.TryParse(part.Substring(separator + 1).Trim(), out count);
            }

            if (key.Length == 0 || count <= 0)
            {
                continue;
            }

            if (!CommanderGameAccess.TryResolveProducibleDefinition(key, out _))
            {
                CommanderPlugin.Log.LogWarning($"StartingReserve entry '{key}' is not a known vehicle or ship.");
                continue;
            }

            // Seeded units carry their normal production price as the paid amount: a disband then refunds half its
            // price like a produced unit (owner report: a seeded Shard Class Corvette gave no cash back on disband,
            // because the seed used to record a paid price of 0 - D35 refunds based on what was paid).
            if (!CommanderReserveService.TryAdd(hq, state, key, count, out string error))
            {
                CommanderPlugin.Log.LogWarning($"StartingReserve '{key} x{count}' not added: {error}");
            }
        }
    }

    /// <summary>Seconds until the next payout, or -1 when the faction's economy has not started. For the UI.</summary>
    internal static float SecondsUntilNextIncome(FactionHQ? hq)
    {
        if (hq == null || !clocks.TryGetValue(hq, out Clock clock) || !clock.Started)
        {
            return -1f;
        }

        return Mathf.Max(0f, clock.NextIncomeAt - Time.unscaledTime);
    }

    /// <summary>Server tick: pays every started faction its income when due. Cheap when nothing is due.</summary>
    internal static void Tick()
    {
        if (clocks.Count == 0 || Time.unscaledTime < nextTickAt)
        {
            return;
        }

        nextTickAt = Time.unscaledTime + tickInterval;
        float now = Time.unscaledTime;

        hqScratch.Clear();
        hqScratch.AddRange(clocks.Keys);
        for (int i = 0; i < hqScratch.Count; i++)
        {
            FactionHQ hq = hqScratch[i];
            if (hq == null || hq.faction == null)
            {
                clocks.Remove(hq!);
                continue;
            }

            if (!clocks.TryGetValue(hq, out Clock pending) || !pending.Started || now < pending.NextIncomeAt)
            {
                continue;
            }

            pending.NextIncomeAt = now + IncomeIntervalSeconds;
            if (!CommanderStateService.TryGetState(hq, out CommanderState state))
            {
                continue;
            }

            float amount = ComputeIncome(hq);
            if (amount > 0f)
            {
                Credit(hq, state, amount, "income");
            }
        }
    }

    /// <summary>
    /// The Commander's per-payout income: the base game's per-player share of <c>regularIncome</c>, which is
    /// <c>0.5 * regularIncome</c> regardless of how many players share the faction, scaled by the multiplier.
    /// </summary>
    internal static float ComputeIncome(FactionHQ? hq)
    {
        float regular = hq != null ? hq.regularIncome : 0f;
        if (regular <= 0f)
        {
            // A mission with income switched off for players still has to leave the Commander solvent.
            regular = Mathf.Max(0f, CommanderSettings.IncomeFallbackRegular);
        }

        return Mathf.Max(0f, 0.5f * regular * CommanderSettings.IncomeMultiplier);
    }

    /// <summary>Adds cash and one cash-flow feed line (D21). Every wallet change goes through here.</summary>
    internal static void Credit(FactionHQ hq, CommanderState state, float amount, string? label)
    {
        if (state == null || amount == 0f || float.IsNaN(amount) || float.IsInfinity(amount))
        {
            return;
        }

        state.Cash = Mathf.Max(0f, state.Cash + amount);
        state.AddTransaction(amount, label);
        state.Revision++;
        CommanderStateService.NotifyChanged(hq);
    }

    /// <summary>Spends from the wallet when it is covered. Returns false and leaves the wallet untouched otherwise.</summary>
    internal static bool TrySpend(FactionHQ hq, CommanderState state, float amount, string? label, out string error)
    {
        if (state == null)
        {
            error = "No Commander state.";
            return false;
        }

        if (amount < 0f || float.IsNaN(amount) || float.IsInfinity(amount))
        {
            error = "Invalid amount.";
            return false;
        }

        if (state.Cash < amount)
        {
            error = $"Not enough cash ({state.Cash:0} of {amount:0}).";
            return false;
        }

        Credit(hq, state, -amount, label);
        error = string.Empty;
        return true;
    }

    /// <summary>Adds Commander score, kept apart from both the player's and the faction's score (D18, D38).</summary>
    internal static void AddScore(FactionHQ hq, CommanderState state, float score)
    {
        if (state == null || score <= 0f || float.IsNaN(score) || float.IsInfinity(score))
        {
            return;
        }

        state.CommanderScore += score;
        state.Revision++;
        CommanderStateService.NotifyChanged(hq);
    }

    internal static void ResetSession()
    {
        clocks.Clear();
        hqScratch.Clear();
        nextTickAt = 0f;
    }

    private static float IncomeIntervalSeconds => Mathf.Max(1f, CommanderSettings.IncomeIntervalSeconds);
}
