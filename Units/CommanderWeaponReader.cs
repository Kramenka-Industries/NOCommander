using System.Collections.Generic;

namespace NuclearOptionCommander;

/// <summary>
/// Reads what a unit's own weapon stations expose (M11-C line of fire, M11-D unit panel): one reader so the hover
/// line and the data sheet never disagree about a weapon's range. Game data only - no curated table (D41): a field
/// the weapon does not have is simply not read.
/// </summary>
internal static class CommanderWeaponReader
{
    /// <summary>One weapon of a unit, as the game data describes it.</summary>
    internal struct WeaponRow
    {
        internal string Name;
        internal bool IsGun;
        internal bool IsMissile;
        internal float MinRange;
        internal float MaxRange;
        internal float MinAltitude;
        internal float MaxAltitude;
        internal float FireInterval;
        internal float PierceDamage;
        internal float BlastDamage;
        internal float HitProbability;
        internal float MuzzleVelocity;
        internal float ArmorEffectiveness;
        internal bool RequiresLineOfSight;
    }

    /// <summary>
    /// Collects one row per distinct <see cref="WeaponInfo"/> on the unit's stations. Several stations often carry
    /// the same weapon, so duplicates are dropped: the sheet lists weapons, not mounts.
    /// </summary>
    internal static void CollectWeapons(Unit? unit, List<WeaponRow> into)
    {
        into.Clear();
        List<WeaponStation>? stations = unit != null ? unit.weaponStations : null;
        if (stations == null)
        {
            return;
        }

        for (int i = 0; i < stations.Count; i++)
        {
            WeaponInfo? info = stations[i]?.WeaponInfo;
            if (info == null || string.IsNullOrEmpty(info.weaponName) || ContainsNamed(into, info.weaponName))
            {
                continue;
            }

            TargetRequirements requirements = info.targetRequirements;
            into.Add(new WeaponRow
            {
                Name = info.weaponName,
                IsGun = info.gun,
                IsMissile = info.missile,
                MinRange = requirements.minRange,
                MaxRange = requirements.maxRange,
                MinAltitude = requirements.minAltitude,
                MaxAltitude = requirements.maxAltitude,
                FireInterval = info.fireInterval,
                PierceDamage = info.pierceDamage,
                BlastDamage = info.blastDamage,
                HitProbability = info.pK,
                MuzzleVelocity = info.muzzleVelocity,
                ArmorEffectiveness = info.armorTierEffectiveness,
                RequiresLineOfSight = requirements.lineOfSight,
            });
        }
    }

    private static bool ContainsNamed(List<WeaponRow> rows, string name)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            if (string.Equals(rows[i].Name, name, System.StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The shortest and longest range of the unit's weapons, in metres: false when no weapon on the unit states a
    /// usable max range (so nothing can be said about whether it can shoot). Shared by the line of fire and the
    /// panel's range summary.
    /// </summary>
    internal static bool TryGetWeaponRange(Unit? unit, out float minRange, out float maxRange)
    {
        minRange = float.MaxValue;
        maxRange = 0f;
        List<WeaponStation>? stations = unit != null ? unit.weaponStations : null;
        if (stations == null)
        {
            minRange = 0f;
            return false;
        }

        for (int i = 0; i < stations.Count; i++)
        {
            WeaponInfo? info = stations[i]?.WeaponInfo;
            if (info == null)
            {
                continue;
            }

            TargetRequirements requirements = info.targetRequirements;
            if (requirements.maxRange <= 0f)
            {
                continue;
            }

            maxRange = UnityEngine.Mathf.Max(maxRange, requirements.maxRange);
            if (requirements.minRange > 0f)
            {
                minRange = UnityEngine.Mathf.Min(minRange, requirements.minRange);
            }
        }

        if (maxRange <= 0f)
        {
            minRange = 0f;
            return false;
        }

        if (minRange == float.MaxValue)
        {
            minRange = 0f;
        }

        return true;
    }
}
