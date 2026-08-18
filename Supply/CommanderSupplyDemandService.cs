using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NuclearOptionCommander;

internal sealed class CommanderSupplyDemandService
{
    private readonly Dictionary<Unit, float> lowAmmoUnits = new();
    private readonly Dictionary<Unit, float> lastAutoResupplyTime = new();
    private readonly List<Unit> staleUnits = new();
    private readonly CommanderSelectionService selectionService;
    private readonly CommanderSupplyHeliService supplyHeliService;
    private FactionHQ? boundHq;
    private float nextScanTime;

    internal static CommanderSupplyDemandService? Instance { get; private set; }

    internal CommanderSupplyDemandService(
        CommanderSelectionService selectionService,
        CommanderSupplyHeliService supplyHeliService)
    {
        this.selectionService = selectionService;
        this.supplyHeliService = supplyHeliService;
        Instance = this;
    }

    internal int LowAmmoCount => lowAmmoUnits.Count;

    internal IReadOnlyDictionary<Unit, float> LowAmmoUnits => lowAmmoUnits;

    internal static string StatusText =>
        Instance != null && Instance.LowAmmoCount > 0
            ? $"LOW AMMO: {Instance.LowAmmoCount} UNIT{(Instance.LowAmmoCount == 1 ? string.Empty : "S")}"
            : string.Empty;

    internal void Activate()
    {
        nextScanTime = CommanderScheduler.Stagger("supply-demand.scan", 2f, 0.3f);
        RefreshBindings();
    }

    internal void Deactivate()
    {
        UnbindHq();
    }

    internal void ResetSession()
    {
        UnbindHq();
        lowAmmoUnits.Clear();
        lastAutoResupplyTime.Clear();
    }

    internal void TickPersistent()
    {
        if (!CommanderSettings.AutoResupplyEnabled)
        {
            return;
        }

        if (!CommanderScheduler.IsDue(ref nextScanTime, 2f))
        {
            return;
        }

        RefreshBindings();
        ScanUnits();
    }

    internal bool TryRequestResupply(Unit unit)
    {
        if (unit == null || unit.disabled)
        {
            return false;
        }

        GlobalPosition target = unit.GlobalPosition();
        bool success = supplyHeliService.RequestAutomaticCargoRun(target);
        if (success)
        {
            lastAutoResupplyTime[unit] = Time.unscaledTime;
            lowAmmoUnits.Remove(unit);
        }

        return success;
    }

    internal float GetAmmoPercent(Unit unit)
    {
        if (unit == null || unit.disabled)
        {
            return 1f;
        }

        return GetLowestAmmoFraction(unit);
    }

    private void ScanUnits()
    {
        FactionHQ? hq = CommanderGameAccess.GetLocalHq();
        if (hq?.factionUnits == null)
        {
            return;
        }

        staleUnits.Clear();
        foreach (KeyValuePair<Unit, float> entry in lowAmmoUnits)
        {
            if (entry.Key == null || entry.Key.disabled)
            {
                staleUnits.Add(entry.Key!);
            }
        }

        for (int i = 0; i < staleUnits.Count; i++)
        {
            lowAmmoUnits.Remove(staleUnits[i]);
        }

        staleUnits.Clear();
        foreach (KeyValuePair<Unit, float> entry in lastAutoResupplyTime)
        {
            if (entry.Key == null || entry.Key.disabled)
            {
                staleUnits.Add(entry.Key!);
            }
        }

        for (int i = 0; i < staleUnits.Count; i++)
        {
            lastAutoResupplyTime.Remove(staleUnits[i]);
        }

        foreach (PersistentID unitId in hq.factionUnits)
        {
            if (!unitId.TryGetUnit(out Unit unit))
            {
                continue;
            }

            if (unit is not GroundVehicle && unit is not Ship)
            {
                continue;
            }

            float ammoFraction = GetLowestAmmoFraction(unit);
            if (ammoFraction >= CommanderSettings.AmmoLowThresholdPercent)
            {
                lowAmmoUnits.Remove(unit);
                continue;
            }

            lowAmmoUnits[unit] = ammoFraction;

            if (!CommanderSettings.AutoResupplyEnabled)
            {
                continue;
            }

            if (lastAutoResupplyTime.TryGetValue(unit, out float lastTime)
                && Time.unscaledTime - lastTime < CommanderSettings.ResupplyCooldownSeconds)
            {
                continue;
            }

            if (selectionService.SelectedUnits.Contains(unit))
            {
                TryRequestResupply(unit);
            }
        }
    }

    private static float GetLowestAmmoFraction(Unit unit)
    {
        if (unit.weaponStations == null || unit.weaponStations.Count == 0)
        {
            return 1f;
        }

        float lowest = 1f;
        for (int i = 0; i < unit.weaponStations.Count; i++)
        {
            WeaponStation station = unit.weaponStations[i];
            if (station == null || station.Cargo)
            {
                continue;
            }

            int maxAmmo = 0;
            if (station.Weapons != null)
            {
                for (int weaponIndex = 0; weaponIndex < station.Weapons.Count; weaponIndex++)
                {
                    Weapon weapon = station.Weapons[weaponIndex];
                    if (weapon != null)
                    {
                        maxAmmo += weapon.GetFullAmmo();
                    }
                }
            }

            if (maxAmmo <= 0)
            {
                continue;
            }

            float fraction = (float)station.Ammo / maxAmmo;
            if (fraction < lowest)
            {
                lowest = fraction;
            }
        }

        return lowest;
    }

    private void RefreshBindings()
    {
        FactionHQ? hq = CommanderGameAccess.GetLocalHq();
        if (ReferenceEquals(hq, boundHq))
        {
            return;
        }

        UnbindHq();
        boundHq = hq;
        if (boundHq?.factionUnits == null)
        {
            return;
        }

        boundHq.onRegisterUnit += OnUnitRegistered;
        boundHq.onRemoveUnit += OnUnitRemoved;
    }

    private void UnbindHq()
    {
        if (boundHq != null)
        {
            boundHq.onRegisterUnit -= OnUnitRegistered;
            boundHq.onRemoveUnit -= OnUnitRemoved;
        }

        boundHq = null;
    }

    private void OnUnitRegistered(Unit unit)
    {
    }

    private void OnUnitRemoved(Unit unit)
    {
        lowAmmoUnits.Remove(unit);
        lastAutoResupplyTime.Remove(unit);
    }
}
