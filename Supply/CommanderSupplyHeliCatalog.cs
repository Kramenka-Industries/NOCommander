using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NuclearOption.SavedMission;
using UnityEngine;

namespace NuclearOptionCommander;

internal sealed partial class CommanderSupplyHeliService
{
    private static readonly FieldInfo? UnitCargoDefaultUnitsField = typeof(UnitCargo).GetField(
        "cargoUnits", BindingFlags.Instance | BindingFlags.NonPublic);

    private static CargoAircraftOption? CreateAircraftOption(AircraftDefinition? definition)
    {
        if (definition?.unitPrefab == null || definition.aircraftParameters == null)
        {
            return null;
        }

        Aircraft? aircraft = definition.unitPrefab.GetComponent<Aircraft>();
        if (aircraft == null || aircraft.weaponManager == null || !HasHeloPilot(aircraft))
        {
            return null;
        }

        HardpointSet[] hardpointSets = aircraft.weaponManager.hardpointSets;
        if (hardpointSets == null || hardpointSets.Length == 0)
        {
            return null;
        }

        List<CargoSlotOption> cargoSlots = new();
        for (int setIndex = 0; setIndex < hardpointSets.Length; setIndex++)
        {
            HardpointSet? hardpointSet = hardpointSets[setIndex];
            List<WeaponMount> mounts = GetCargoMounts(hardpointSet);
            if (mounts.Count == 0)
            {
                continue;
            }

            List<CargoOption> options = BuildCargoOptions(definition, hardpointSet!, setIndex, mounts);
            if (options.Count == 0)
            {
                continue;
            }

            string slotLabel = !string.IsNullOrWhiteSpace(hardpointSet!.name)
                ? hardpointSet.name
                : $"Cargo {setIndex + 1}";
            bool combinedBay = IsCombinedCargoBay(hardpointSets, setIndex, slotLabel);
            cargoSlots.Add(new CargoSlotOption(setIndex, slotLabel, options, combinedBay));
        }

        if (cargoSlots.Count == 0)
        {
            return null;
        }

        return new CargoAircraftOption(
            definition,
            GetAircraftLabel(definition),
            cargoSlots,
            hardpointSets);
    }

    private static List<CargoOption> BuildCargoOptions(
        AircraftDefinition definition,
        HardpointSet hardpointSet,
        int setIndex,
        List<WeaponMount> cargoMounts)
    {
        List<CargoOption> result = new();
        HashSet<string> seen = new(StringComparer.Ordinal);

        AddPreset(definition.aircraftParameters.DefaultPlayerLoadout, setIndex, cargoMounts);
        StandardLoadout[]? standardLoadouts = definition.aircraftParameters.StandardLoadouts;
        if (standardLoadouts != null)
        {
            for (int i = 0; i < standardLoadouts.Length; i++)
            {
                if (standardLoadouts[i] != null && !standardLoadouts[i].disabled)
                {
                    AddPreset(standardLoadouts[i].loadout, setIndex, cargoMounts);
                }
            }
        }

        for (int i = 0; i < cargoMounts.Count; i++)
        {
            List<UnitDefinition> prefabDefaults = GetPrefabCargoUnits(cargoMounts[i]);
            if (prefabDefaults.Count > 0)
            {
                AddOption(cargoMounts[i], new CargoLoad(prefabDefaults));
            }
        }

        if (result.Count == 0)
        {
            CargoLimits limits = new(hardpointSet.dimensions, hardpointSet.massLimit);
            List<UnitDefinition> fitting = new();
            foreach (UnitDefinition value in Encyclopedia.Lookup.Values)
            {
                if (CargoManagerUI.AllowedAndFits(limits, 0f, value))
                {
                    fitting.Add(value);
                }
            }

            fitting.Sort(static (left, right) => left.mass.CompareTo(right.mass));
            for (int i = 0; i < fitting.Count; i++)
            {
                for (int mountIndex = 0; mountIndex < cargoMounts.Count; mountIndex++)
                {
                    CargoLoad load = BuildFilledCargoLoad(limits, fitting[i]);
                    AddOption(cargoMounts[mountIndex], load);
                }
            }
        }

        if (result.Count == 0)
        {
            for (int i = 0; i < cargoMounts.Count; i++)
            {
                AddOption(cargoMounts[i], new CargoLoad());
            }
        }

        return result;

        void AddPreset(Loadout? loadout, int hardpointIndex, List<WeaponMount> mounts)
        {
            if (loadout == null || hardpointIndex < 0 || hardpointIndex >= loadout.mounts.Count)
            {
                return;
            }

            Loadout.Mount mount = loadout.mounts[hardpointIndex];
            if (mount.MountType != MountType.Cargo || mount.WeaponMount == null)
            {
                return;
            }
            if (!mounts.Contains(mount.WeaponMount))
            {
                return;
            }

            AddOption(mount.WeaponMount, mount.CargoLoad ?? new CargoLoad());
        }

        void AddOption(WeaponMount mount, CargoLoad cargoLoad)
        {
            CargoLoad clone = cargoLoad.Clone();
            List<UnitDefinition> definitions = ResolveCargoDefinitions(clone);
            string key = BuildCargoOptionKey(mount, definitions);
            if (!seen.Add(key))
            {
                return;
            }

            result.Add(new CargoOption(mount, clone, definitions));
        }
    }

    private static CargoLoad BuildFilledCargoLoad(CargoLimits limits, UnitDefinition definition)
    {
        CargoLoad load = new();
        RectPacker packer = new(limits.dimensions.x, limits.dimensions.z);
        float mass = 0f;
        for (int i = 0; i < Loadout.MAX_CARGO_UNITS; i++)
        {
            if (definition.height > limits.dimensions.y
                || definition.width <= 0f
                || definition.length <= 0f
                || definition.mass <= 0f
                || definition.mass > limits.massLimit - mass
                || !packer.Insert(definition.width, definition.length).HasValue)
            {
                break;
            }

            load.CarriedUnits.Add(definition.jsonKey);
            mass += definition.mass;
        }
        return load;
    }

    private static List<UnitDefinition> ResolveCargoDefinitions(CargoLoad cargoLoad)
    {
        List<UnitDefinition> definitions = new();
        for (int i = 0; i < cargoLoad.CarriedUnits.Count; i++)
        {
            string key = cargoLoad.CarriedUnits[i];
            if (Encyclopedia.Lookup.TryGetValue(key, out UnitDefinition definition))
            {
                definitions.Add(definition);
            }
        }
        return definitions;
    }

    private static List<UnitDefinition> GetPrefabCargoUnits(WeaponMount mount)
    {
        List<UnitDefinition> result = new();
        if (mount?.prefab == null)
        {
            return result;
        }

        UnitCargo? unitCargo = mount.prefab.GetComponentInChildren<UnitCargo>(true);
        if (unitCargo == null)
        {
            return result;
        }

        if (UnitCargoDefaultUnitsField?.GetValue(unitCargo) is IEnumerable defaults)
        {
            foreach (object? item in defaults)
            {
                if (item is UnitDefinition definition && definition.jsonKey != null)
                {
                    result.Add(definition);
                }
            }
        }
        return result;
    }

    private static string BuildCargoOptionKey(WeaponMount mount, List<UnitDefinition> definitions)
    {
        string mountKey = !string.IsNullOrWhiteSpace(mount.jsonKey) ? mount.jsonKey : mount.name;
        if (definitions.Count == 0)
        {
            return mountKey + "|";
        }

        List<string> keys = new(definitions.Count);
        for (int i = 0; i < definitions.Count; i++)
        {
            keys.Add(definitions[i].jsonKey ?? definitions[i].name);
        }
        keys.Sort(StringComparer.Ordinal);
        return mountKey + "|" + string.Join(",", keys);
    }

    private static bool IsCombinedCargoBay(HardpointSet[] sets, int setIndex, string label)
    {
        if (label.IndexOf("combined", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return true;
        }

        int cargoConflicts = 0;
        for (int i = 0; i < sets.Length; i++)
        {
            if (i != setIndex && GetCargoMounts(sets[i]).Count > 0 && SetsConflict(sets, setIndex, i))
            {
                cargoConflicts++;
            }
        }

        return cargoConflicts >= 2;
    }

    private static Loadout BuildSelectedCargoLoadout(
        CargoAircraftOption aircraft,
        Airbase airbase,
        FactionHQ hq,
        bool includeEcm,
        bool includeCountermeasures,
        bool fillRemaining,
        out int cargoCount,
        out string cargoLabel,
        out string supportSummary)
    {
        Loadout loadout = CreateEmptyLoadout(aircraft.HardpointSets.Length);
        List<string> labels = new();
        cargoCount = 0;
        for (int i = 0; i < aircraft.CargoSlots.Count; i++)
        {
            CargoSlotOption slot = aircraft.CargoSlots[i];
            CargoOption? option = slot.SelectedOption;
            if (option == null || option.CarriedUnitCount <= 0)
            {
                continue;
            }

            PlaceCargoAndClearNonCargo(loadout, aircraft.HardpointSets, slot.HardpointIndex, option);
            int hardpointCount = Mathf.Max(aircraft.HardpointSets[slot.HardpointIndex].hardpoints?.Count ?? 0, 1);
            cargoCount += option.CarriedUnitCount * hardpointCount;
            labels.Add(option.Label);
        }

        cargoLabel = cargoCount == 1 && labels.Count > 0
            ? labels[0]
            : $"{cargoCount} cargo loads";

        bool ecmAdded = !includeEcm || LoadoutContains(loadout, mount => mount.info?.jammer == true);
        bool countermeasureAdded = !includeCountermeasures || LoadoutContains(loadout, mount => mount.countermeasure);
        if (!ecmAdded)
        {
            ecmAdded = TryAddSupportMount(loadout, aircraft.HardpointSets, airbase, hq, mount => mount.info?.jammer == true);
        }
        if (!countermeasureAdded)
        {
            countermeasureAdded = TryAddSupportMount(loadout, aircraft.HardpointSets, airbase, hq, mount => mount.countermeasure);
        }
        if (fillRemaining)
        {
            FillRemainingMounts(loadout, aircraft.HardpointSets, airbase, hq);
        }

        supportSummary = $"ECM={(includeEcm ? (ecmAdded ? "added" : "unavailable") : "off")}, CM={(includeCountermeasures ? (countermeasureAdded ? "added" : "unavailable") : "off")}, fillRest={fillRemaining}";
        return loadout;
    }

    private static Loadout CreateEmptyLoadout(int hardpointCount)
    {
        return CommanderLoadoutUtility.CreateEmpty(hardpointCount);
    }

    private static bool LoadoutContains(Loadout loadout, Predicate<WeaponMount> predicate)
    {
        for (int i = 0; i < CommanderLoadoutUtility.MountCount(loadout); i++)
        {
            WeaponMount? mount = CommanderLoadoutUtility.GetWeaponMount(loadout, i);
            if (mount != null && predicate(mount))
            {
                return true;
            }
        }
        return false;
    }

    private static bool TryAddSupportMount(
        Loadout loadout,
        HardpointSet[] sets,
        Airbase airbase,
        FactionHQ hq,
        Predicate<WeaponMount> predicate)
    {
        List<(int index, WeaponMount mount)> candidates = new();
        List<WeaponMount> available = new();
        for (int i = 0; i < sets.Length; i++)
        {
            if (CommanderLoadoutUtility.GetWeaponMount(loadout, i) != null || SlotBlocked(loadout, sets, i))
            {
                continue;
            }

            WeaponChecker.GetAvailableWeaponsNonAlloc(null, sets[i], airbase, hq, allowEmpty: false, available);
            for (int mountIndex = 0; mountIndex < available.Count; mountIndex++)
            {
                WeaponMount mount = available[mountIndex];
                if (!IsRuntimeCargoMount(mount) && predicate(mount))
                {
                    candidates.Add((i, mount));
                }
            }
        }

        if (candidates.Count == 0)
        {
            return false;
        }

        (int index, WeaponMount mount) selected = candidates[UnityEngine.Random.Range(0, candidates.Count)];
        CommanderLoadoutUtility.SetWeaponMount(loadout, selected.index, selected.mount);
        return true;
    }

    private static void FillRemainingMounts(Loadout loadout, HardpointSet[] sets, Airbase airbase, FactionHQ hq)
    {
        List<WeaponMount> available = new();
        for (int i = 0; i < sets.Length; i++)
        {
            if (CommanderLoadoutUtility.GetWeaponMount(loadout, i) != null || SlotBlocked(loadout, sets, i))
            {
                continue;
            }

            WeaponChecker.GetAvailableWeaponsNonAlloc(null, sets[i], airbase, hq, allowEmpty: false, available);
            for (int candidateIndex = available.Count - 1; candidateIndex >= 0; candidateIndex--)
            {
                WeaponMount candidate = available[candidateIndex];
                if (IsRuntimeCargoMount(candidate) || candidate.Troops || candidate.info?.troops == true)
                {
                    available.RemoveAt(candidateIndex);
                }
            }
            if (available.Count > 0)
            {
                CommanderLoadoutUtility.SetWeaponMount(loadout, i, available[UnityEngine.Random.Range(0, available.Count)]);
            }
        }
    }

    private static bool SlotBlocked(Loadout loadout, HardpointSet[] sets, int slotIndex)
    {
        for (int i = 0; i < CommanderLoadoutUtility.MountCount(loadout); i++)
        {
            if (CommanderLoadoutUtility.GetWeaponMount(loadout, i) != null && i != slotIndex && SetsConflict(sets, slotIndex, i))
            {
                return true;
            }
        }
        return false;
    }

    private static void PlaceCargoAndClearNonCargo(
        Loadout loadout,
        HardpointSet[] sets,
        int selectedIndex,
        CargoOption cargoOption)
    {
        for (int i = 0; i < CommanderLoadoutUtility.MountCount(loadout); i++)
        {
            if (i != selectedIndex
                && loadout.mounts[i].MountType == MountType.Weapon
                && SetsConflict(sets, selectedIndex, i))
            {
                CommanderLoadoutUtility.SetMount(loadout, i, Loadout.Mount.Empty);
            }
        }

        CommanderLoadoutUtility.SetMount(
            loadout,
            selectedIndex,
            new Loadout.Mount(cargoOption.Mount, cargoOption.CargoLoad.Clone()));
    }

    private static void PlaceCargoAndClearNonCargo(
        Loadout loadout,
        HardpointSet[] sets,
        int selectedIndex,
        WeaponMount cargoMount)
    {
        for (int i = 0; i < CommanderLoadoutUtility.MountCount(loadout); i++)
        {
            if (i != selectedIndex
                && loadout.mounts[i].MountType == MountType.Weapon
                && SetsConflict(sets, selectedIndex, i))
            {
                CommanderLoadoutUtility.SetMount(loadout, i, Loadout.Mount.Empty);
            }
        }

        CommanderLoadoutUtility.SetMount(
            loadout,
            selectedIndex,
            new Loadout.Mount(cargoMount, new CargoLoad()));
    }

    private static bool SetsConflict(HardpointSet[] sets, int first, int second)
    {
        return ContainsIndex(sets[first].precludingHardpointSets, second)
            || ContainsIndex(sets[second].precludingHardpointSets, first);
    }

    private static bool ContainsIndex(List<byte>? indices, int index)
    {
        return indices != null && index <= byte.MaxValue && indices.Contains((byte)index);
    }

    private static List<WeaponMount> GetCargoMounts(HardpointSet? set)
    {
        List<WeaponMount> result = new();
        if (set?.weaponOptions == null)
        {
            return result;
        }

        for (int i = 0; i < set.weaponOptions.Count; i++)
        {
            WeaponMount? mount = set.weaponOptions[i];
            if (IsRuntimeCargoMount(mount) && !result.Contains(mount!))
            {
                result.Add(mount!);
            }
        }

        return result;
    }

    private static void Shuffle<T>(List<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int swapIndex = UnityEngine.Random.Range(0, i + 1);
            (list[i], list[swapIndex]) = (list[swapIndex], list[i]);
        }
    }

    private static bool IsRuntimeCargoMount(WeaponMount? mount)
    {
        return mount != null && mount.Cargo && mount.info != null && mount.info.cargo;
    }

    private static bool HasHeloPilot(Aircraft aircraft)
    {
        if (aircraft.pilots == null)
        {
            return false;
        }

        for (int i = 0; i < aircraft.pilots.Length; i++)
        {
            Pilot? pilot = aircraft.pilots[i];
            if (pilot != null && (pilot.pilotType == Pilot.PilotType.Helo || pilot.pilotType == Pilot.PilotType.Tiltwing))
            {
                return true;
            }
        }

        return false;
    }

    private static string GetAircraftLabel(AircraftDefinition definition)
    {
        if (!string.IsNullOrWhiteSpace(definition.unitName))
        {
            return definition.unitName;
        }

        return !string.IsNullOrWhiteSpace(definition.code) ? definition.code : definition.name;
    }

    internal sealed class CargoOption
    {
        internal CargoOption(WeaponMount mount, CargoLoad cargoLoad, List<UnitDefinition> definitions)
        {
            Mount = mount;
            CargoLoad = cargoLoad;
            Definitions = definitions;
            Label = BuildLabel(mount, definitions);
            CarriedUnitCount = definitions.Count;
            AmmunitionCapacity = ComputeAmmunitionCapacity(definitions);
            SupportsAirdrop = ComputeSupportsAirdrop(definitions);
            IsJacknife = ComputeIsJacknife(definitions);
            IsNavalSupply = ComputeIsNavalSupply(mount, definitions);
        }

        internal WeaponMount Mount { get; }
        internal CargoLoad CargoLoad { get; }
        internal List<UnitDefinition> Definitions { get; }
        internal string Label { get; }
        internal int CarriedUnitCount { get; }
        internal float AmmunitionCapacity { get; }
        internal bool SupportsAirdrop { get; }
        internal bool IsJacknife { get; }
        internal bool IsNavalSupply { get; }

        private static string BuildLabel(WeaponMount mount, List<UnitDefinition> definitions)
        {
            if (definitions.Count == 1)
            {
                if (!string.IsNullOrWhiteSpace(definitions[0].unitName))
                {
                    return definitions[0].unitName;
                }
                if (!string.IsNullOrWhiteSpace(definitions[0].code))
                {
                    return definitions[0].code;
                }
            }

            if (definitions.Count > 1)
            {
                bool same = true;
                for (int i = 1; i < definitions.Count; i++)
                {
                    if (!string.Equals(definitions[i].unitName, definitions[0].unitName, StringComparison.OrdinalIgnoreCase))
                    {
                        same = false;
                        break;
                    }
                }

                if (same && !string.IsNullOrWhiteSpace(definitions[0].unitName))
                {
                    return $"{definitions.Count}x {definitions[0].unitName}";
                }

                return $"{definitions.Count} cargo units";
            }

            if (!string.IsNullOrWhiteSpace(mount.mountName))
            {
                return mount.mountName;
            }

            return !string.IsNullOrWhiteSpace(mount.info?.weaponName) ? mount.info!.weaponName : mount.name;
        }

        private static float ComputeAmmunitionCapacity(List<UnitDefinition> definitions)
        {
            float capacity = 0f;
            for (int i = 0; i < definitions.Count; i++)
            {
                capacity += GetCargoSupply(definitions[i]);
            }
            return capacity;
        }

        private static bool ComputeSupportsAirdrop(List<UnitDefinition> definitions)
        {
            if (definitions.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < definitions.Count; i++)
            {
                UnitDefinition definition = definitions[i];
                if (definition.unitPrefab == null)
                {
                    return false;
                }

                if (definition.unitPrefab.GetComponent<GroundVehicle>() != null)
                {
                    if (!definition.IsAirdroppable)
                    {
                        return false;
                    }
                    continue;
                }

                Container? container = definition.unitPrefab.GetComponent<Container>();
                if (container == null || ContainerParachuteField?.GetValue(container) == null)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool ComputeIsJacknife(List<UnitDefinition> definitions)
        {
            for (int i = 0; i < definitions.Count; i++)
            {
                if (IsJacknifeCargoDefinition(definitions[i]))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool ComputeIsNavalSupply(WeaponMount mount, List<UnitDefinition> definitions)
        {
            if (mount.info?.rearmShip == true)
            {
                return true;
            }

            for (int i = 0; i < definitions.Count; i++)
            {
                Rearmer? rearmer = definitions[i].unitPrefab != null
                    ? definitions[i].unitPrefab.GetComponentInChildren<Rearmer>(true)
                    : null;
                if (rearmer != null && rearmer.Naval)
                {
                    return true;
                }
            }
            return false;
        }
    }

    internal sealed class CargoAircraftOption
    {
        internal CargoAircraftOption(
            AircraftDefinition definition,
            string label,
            List<CargoSlotOption> cargoSlots,
            HardpointSet[] hardpointSets)
        {
            Definition = definition;
            Label = label;
            CargoSlots = cargoSlots;
            HardpointSets = hardpointSets;
        }

        internal AircraftDefinition Definition { get; }
        internal string Label { get; }
        internal List<CargoSlotOption> CargoSlots { get; }
        internal HardpointSet[] HardpointSets { get; }
    }

    internal sealed class CargoSlotOption
    {
        private int selectedIndex = -1;

        internal CargoSlotOption(int hardpointIndex, string label, List<CargoOption> options, bool combinedBay)
        {
            HardpointIndex = hardpointIndex;
            Label = label;
            Options = options;
            IsCombinedBay = combinedBay;
        }

        internal int HardpointIndex { get; }
        internal string Label { get; }
        internal List<CargoOption> Options { get; }
        internal bool IsCombinedBay { get; }
        internal CargoOption? SelectedOption => selectedIndex >= 0 && selectedIndex < Options.Count
            ? Options[selectedIndex]
            : null;

        internal void CycleSelection()
        {
            selectedIndex++;
            if (selectedIndex >= Options.Count)
            {
                selectedIndex = -1;
            }
        }

        internal void Select(int index)
        {
            selectedIndex = index >= 0 && index < Options.Count ? index : -1;
        }

        internal void Clear()
        {
            selectedIndex = -1;
        }
    }

    internal sealed class AirbaseOption
    {
        internal AirbaseOption(Airbase airbase, string label, float distance, bool ready)
        {
            Airbase = airbase;
            Label = label;
            Distance = distance;
            Ready = ready;
        }

        internal Airbase Airbase { get; }
        internal string Label { get; }
        internal float Distance { get; }
        internal bool Ready { get; }
    }
}
