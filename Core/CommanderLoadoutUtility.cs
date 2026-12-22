using System.Collections.Generic;
using NuclearOption.SavedMission;

namespace NuclearOptionCommander;

/// <summary>
/// Bridges mod code to the 0.35.x Loadout model where each hardpoint entry is a
/// <see cref="Loadout.Mount"/> (weapon or cargo with its own <see cref="CargoLoad"/>).
/// Use these helpers instead of touching <c>loadout.mounts</c> indices directly so
/// empty slots stay consistent across Air Command and Supply Heli code paths.
/// </summary>
internal static class CommanderLoadoutUtility
{
    internal static int MountCount(Loadout loadout)
    {
        return loadout.mounts.Count;
    }

    internal static WeaponMount? GetWeaponMount(Loadout loadout, int index)
    {
        if (index < 0 || index >= loadout.mounts.Count)
        {
            return null;
        }

        return loadout.mounts[index].WeaponMount;
    }

    internal static Loadout.Mount GetMount(Loadout loadout, int index)
    {
        return index >= 0 && index < loadout.mounts.Count ? loadout.mounts[index] : Loadout.Mount.Empty;
    }

    internal static void SetWeaponMount(Loadout loadout, int index, WeaponMount? mount)
    {
        Loadout.Mount entry = mount == null
            ? Loadout.Mount.Empty
            : Loadout.Mount.FromWeaponMountSafe(mount);
        SetMount(loadout, index, entry);
    }

    internal static void SetMount(Loadout loadout, int index, Loadout.Mount mount)
    {
        while (loadout.mounts.Count <= index)
        {
            loadout.mounts.Add(Loadout.Mount.Empty);
        }

        loadout.mounts[index] = mount;
    }

    internal static void AddWeaponMount(Loadout loadout, WeaponMount? mount)
    {
        loadout.mounts.Add(mount == null ? Loadout.Mount.Empty : Loadout.Mount.FromWeaponMountSafe(mount));
    }

    internal static void AddCargoMount(Loadout loadout, WeaponMount mount, CargoLoad? cargoLoad)
    {
        loadout.mounts.Add(new Loadout.Mount(mount, cargoLoad ?? new CargoLoad()));
    }

    internal static Loadout CreateEmpty(int hardpointCount)
    {
        Loadout loadout = new();
        EnsureLength(loadout, hardpointCount);
        return loadout;
    }

    internal static void EnsureLength(Loadout loadout, int count)
    {
        while (loadout.mounts.Count < count)
        {
            loadout.mounts.Add(Loadout.Mount.Empty);
        }

        if (loadout.mounts.Count > count)
        {
            loadout.mounts.RemoveRange(count, loadout.mounts.Count - count);
        }
    }

    internal static Loadout Clone(Loadout? source)
    {
        if (source == null)
        {
            return new Loadout();
        }

        return source.Clone() ?? new Loadout();
    }

    internal static IEnumerable<WeaponMount> EnumerateWeaponMounts(Loadout loadout)
    {
        for (int i = 0; i < loadout.mounts.Count; i++)
        {
            WeaponMount? mount = loadout.mounts[i].WeaponMount;
            if (mount != null)
            {
                yield return mount;
            }
        }
    }
}
