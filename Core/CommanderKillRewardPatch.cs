using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Redirects the money of a kill to the Commander when the kill was scored by a unit the Commander paid for (D5).
/// The base <see cref="Unit.ReportKilled(KillCause)"/> splits the reward by damage share and pays each attacker's
/// faction <c>funds * playerTaxRate</c> plus a human owner <c>funds * (1 - playerTaxRate)</c>. Commander units are
/// spawned without a player, so only the fraction cut is actually paid for them - which is a plain
/// <c>FactionHQ.AddFunds</c> and can be taken back exactly, leaving 100% of the reward to the Commander wallet.
/// The faction's war-effort score is deliberately left alone: <c>FactionHQ.AddScore</c> feeds
/// <c>MissionManager.currentEscalation</c>, which only ever rises, so a kill's score cannot be undone and enemies
/// destroyed by the Commander's force should escalate the war like any other kill.
/// Server only: <see cref="Unit.ReportKilled(KillCause)"/> is itself server-side.
/// </summary>
[HarmonyPatch]
internal static class CommanderKillRewardPatch
{
    private const float MinimumShare = 0.01f;

    private static readonly FieldInfo? DamageCreditField = AccessTools.Field(typeof(Unit), "damageCredit");
    private static bool loggedWrongFaction;
    private static bool loggedPaidPlayer;

    /// <summary>The damage-share map the base method reads: attacker PersistentID -> damage dealt.</summary>
    private static Dictionary<PersistentID, float>? GetDamageCredit(Unit unit)
    {
        return DamageCreditField?.GetValue(unit) as Dictionary<PersistentID, float>;
    }

    [HarmonyPatch(typeof(Unit), nameof(Unit.ReportKilled), new[] { typeof(KillCause) })]
    [HarmonyPostfix]
    private static void ReportKilledPostfix(Unit __instance)
    {
        try
        {
            if (!CommanderStateService.Active || !CommanderStateService.IsServer || !CommanderOwnershipService.HasAny)
            {
                return;
            }

            // A Commander unit that just died frees its cap slot and stops earning kill income; the loss also feeds
            // the unit-lost alert (UI-3).
            uint killedId = __instance.persistentID.Id;
            if (CommanderOwnershipService.TryGetOwner(killedId, out FactionHQ killedOwner))
            {
                CommanderAlertService.NotifyUnitLost(killedOwner, CommanderGameAccess.GetUnitLabel(__instance), __instance.transform.position);
            }

            CommanderOwnershipService.Unregister(killedId);

            if (!UnitRegistry.TryGetPersistentUnit(__instance.persistentID, out PersistentUnit target) || target == null)
            {
                return;
            }

            Dictionary<PersistentID, float>? credit = GetDamageCredit(__instance);
            if (credit == null || credit.Count == 0)
            {
                return;
            }

            FactionHQ? targetHq = target.GetHQ();
            if (targetHq == null)
            {
                // The base method pays nothing when the killed unit has no HQ; mirror that.
                return;
            }

            float total = 0f;
            foreach (KeyValuePair<PersistentID, float> entry in credit)
            {
                total += entry.Value;
            }

            if (total <= 0f)
            {
                return;
            }

            float targetValue = target.definition != null ? target.definition.value : 0f;
            float sqrtValue = Mathf.Sqrt(Mathf.Max(0f, targetValue));
            string targetLabel = CommanderGameAccess.GetUnitLabel(__instance);

            foreach (KeyValuePair<PersistentID, float> entry in credit)
            {
                float share = entry.Value / total;
                if (share < MinimumShare)
                {
                    continue;
                }

                if (!CommanderOwnershipService.TryGetOwner(entry.Key.Id, out FactionHQ ownerHq))
                {
                    continue;
                }

                if (!UnitRegistry.TryGetPersistentUnit(entry.Key, out PersistentUnit attacker) || attacker == null)
                {
                    continue;
                }

                FactionHQ? attackerHq = attacker.GetHQ();
                if (attackerHq == null || ReferenceEquals(attackerHq, targetHq))
                {
                    continue;
                }

                if (!ReferenceEquals(attackerHq, ownerHq) && !loggedWrongFaction)
                {
                    loggedWrongFaction = true;
                    CommanderPlugin.Log.LogWarning("Commander-owned unit changed faction; kill reward credited to its owner.");
                }

                if (attacker.player != null)
                {
                    // The base method already paid the human owner's share, which cannot be reversed cleanly.
                    if (!loggedPaidPlayer)
                    {
                        loggedPaidPlayer = true;
                        CommanderPlugin.Log.LogWarning(
                            "Commander unit has a player owner; its kill reward was left with the base game.");
                    }

                    continue;
                }

                // Exactly what the base method paid the faction for this attacker.
                float rewardScore = sqrtValue * share;
                float funds = rewardScore * attackerHq.killReward;
                float factionCut = funds * attackerHq.playerTaxRate;
                if (factionCut != 0f)
                {
                    attackerHq.AddFunds(-factionCut);
                }

                if (!CommanderStateService.TryGetState(ownerHq, out CommanderState state))
                {
                    continue;
                }

                float payout = funds * CommanderSettings.KillRewardMultiplier;
                if (payout > 0f)
                {
                    CommanderEconomyService.Credit(ownerHq, state, payout, $"kill: {targetLabel}");
                }

                CommanderEconomyService.AddScore(ownerHq, state, rewardScore);
            }
        }
        catch (System.Exception exception)
        {
            // A throw inside a Harmony postfix would propagate into the game's kill handling.
            CommanderPlugin.Log.LogWarning($"Commander kill reward failed: {exception.Message}");
        }
    }
}
