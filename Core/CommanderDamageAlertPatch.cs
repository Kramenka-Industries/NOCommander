using HarmonyLib;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Feeds the under-attack ping (UI-3): a postfix on <see cref="UnitPart.ApplyDamage"/> reports damage taken by a
/// Commander-owned unit or building to <see cref="CommanderAlertService"/>, which throttles it per object and puts
/// the ping into the synced state. The method runs on the server for real damage (the client copy arrives through
/// RpcDamage too), so the server check keeps the alert authoritative and non-duplicated.
/// </summary>
[HarmonyPatch(typeof(UnitPart), nameof(UnitPart.ApplyDamage))]
internal static class CommanderDamageAlertPatch
{
    [HarmonyPostfix]
    private static void ApplyDamagePostfix(
        UnitPart __instance,
        float netPierceDamage,
        float netBlastDamage,
        float netFireDamage,
        float netImpactDamage)
    {
        try
        {
            if (!CommanderStateService.Active
                || !CommanderStateService.IsServer
                || netPierceDamage + netBlastDamage + netFireDamage + netImpactDamage <= 0.01f)
            {
                return;
            }

            Unit? unit = __instance != null ? __instance.parentUnit : null;
            if (unit == null || unit.disabled)
            {
                return;
            }

            uint unitId = unit.persistentID.Id;
            if (unitId == 0u)
            {
                return;
            }

            if (CommanderOwnershipService.TryGetOwner(unitId, out FactionHQ owner)
                || CommanderOwnershipService.TryGetBuildingOwner(unitId, out owner))
            {
                CommanderAlertService.NotifyUnderAttack(owner, unitId, unit.transform.position);
            }
        }
        catch (System.Exception exception)
        {
            CommanderPlugin.Log.LogWarning($"Commander damage alert failed: {exception.Message}");
        }
    }
}
