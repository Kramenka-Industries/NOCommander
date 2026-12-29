using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>What a ground unit is for the towing system (M15, D53).</summary>
internal enum CommanderUnitClass : byte
{
    /// <summary>Neither list names it: it is hauled by nothing.</summary>
    None = 0,

    /// <summary>A trailer-like unit: a tractor (HLT-T / Truck2-T family) pulls it.</summary>
    Trailer = 1,

    /// <summary>A container-like unit: a flatbed (HLT-L / Truck2-L family) carries it.</summary>
    Container = 2,
}

/// <summary>
/// The editable class lists that decide what a tractor pulls and what a flatbed carries (M15, D53, owner request:
/// "Make a yaml list to customize what is trailer like and what is container like").
///
/// <para>The file is <c>BepInEx/config/NuclearOptionCommander.classes.yml</c>: a two-list document with the keys
/// <c>trailers:</c> and <c>containers:</c> and one <c>- item</c> per line. Items are matched case-insensitively and
/// trimmed against a definition's <c>jsonKey</c>, <c>code</c>, <c>unitName</c> and the display label, so a player can
/// write the name they see in the game ("Stratolance R9 Launcher") or the code the data uses. A missing file is
/// written with the built-in defaults; a present file replaces both lists. An entry that matches no unit is logged
/// once so a typo is visible. The file is re-read when its timestamp changes.</para>
///
/// <para>The base game has no trailer mechanic at all, so the lists are the only authority: the old
/// <c>manpower == 0</c> heuristic is kept for the *category label* only (so a trailer-like unit still reads
/// "Trailer" on the card) and is never used to decide whether something can be towed.</para>
/// </summary>
internal static class CommanderUnitClassCatalog
{
    private const string FileName = "NuclearOptionCommander.classes.yml";
    private const float ReloadCheckIntervalSeconds = 2f;

    private const string TrailerKey = "trailers";
    private const string ContainerKey = "containers";

    private static readonly string[] DefaultTrailers =
    {
        "hlt-cram",
        "stratolance r9 launcher",
        "hlt-hel",
    };

    private static readonly string[] DefaultContainers =
    {
        "slmmr-a3 sam",
        "ram45 sam launcher",
        "sky sentry aaa",
        "radar container",
        "r9 stratolance sam launcher",
    };

    private static readonly List<string> trailers = new();
    private static readonly List<string> containers = new();
    private static readonly HashSet<string> loggedUnmatched = new();
    private static readonly HashSet<string> loggedOverlap = new();
    private static string loadedPath = string.Empty;
    private static DateTime loadedStamp = DateTime.MinValue;
    private static float nextReloadCheckAt;
    private static bool loaded;

    /// <summary>The file the lists are read from (and written to when it does not exist).</summary>
    internal static string FilePath => Path.Combine(Paths.ConfigPath, FileName);

    internal static void ResetCache()
    {
        loaded = false;
        loadedPath = string.Empty;
        loadedStamp = DateTime.MinValue;
        nextReloadCheckAt = 0f;
        trailers.Clear();
        containers.Clear();
        loggedUnmatched.Clear();
        loggedOverlap.Clear();
        fleetScratch.Clear();
        nextUnmatchedLogAt = 0f;
    }

    /// <summary>
    /// The class of a definition: <see cref="CommanderUnitClass.Trailer"/> when the trailers list names it,
    /// <see cref="CommanderUnitClass.Container"/> when the containers list does, otherwise
    /// <see cref="CommanderUnitClass.None"/>. A definition named in both lists is a trailer and the overlap is logged
    /// (D53: one class only, trailers wins).
    /// </summary>
    internal static CommanderUnitClass Classify(UnitDefinition? definition)
    {
        EnsureLoaded();
        if (definition == null || definition is not VehicleDefinition)
        {
            return CommanderUnitClass.None;
        }

        bool trailer = Matches(trailers, definition);
        bool container = Matches(containers, definition);
        if (trailer && container)
        {
            string key = definition.jsonKey ?? definition.code ?? definition.unitName ?? string.Empty;
            if (key.Length > 0 && loggedOverlap.Add(key))
            {
                CommanderPlugin.Log.LogWarning(
                    $"Commander unit classes: '{key}' is listed as both trailer and container; it is treated as a trailer.");
            }

            return CommanderUnitClass.Trailer;
        }

        return trailer ? CommanderUnitClass.Trailer
            : container ? CommanderUnitClass.Container
            : CommanderUnitClass.None;
    }

    internal static bool IsTrailer(UnitDefinition? definition)
    {
        return Classify(definition) == CommanderUnitClass.Trailer;
    }

    internal static bool IsContainer(UnitDefinition? definition)
    {
        return Classify(definition) == CommanderUnitClass.Container;
    }

    /// <summary>True when the class is one that needs a hauler to move (trailer or container).</summary>
    internal static bool IsPayload(UnitDefinition? definition)
    {
        return Classify(definition) != CommanderUnitClass.None;
    }

    /// <summary>The class a unit definition needs as its hauler: a trailer needs a tractor, a container a flatbed.</summary>
    internal static string HaulerFamilyName(CommanderUnitClass unitClass)
    {
        return unitClass == CommanderUnitClass.Container ? "Flatbed" : "Tractor";
    }

    /// <summary>
    /// True when this hauler can carry the payload class: a tractor (HLT-T / Truck2-T family) pulls trailers, a
    /// flatbed (HLT-L / Truck2-L family) carries containers (M15, D53).
    /// </summary>
    internal static bool CanHaul(UnitDefinition? hauler, CommanderUnitClass payloadClass)
    {
        if (hauler is not VehicleDefinition vehicleDefinition || payloadClass == CommanderUnitClass.None)
        {
            return false;
        }

        return payloadClass == CommanderUnitClass.Trailer ? IsTractor(vehicleDefinition) : IsFlatbed(vehicleDefinition);
    }

    internal static bool IsTractor(VehicleDefinition? definition)
    {
        return MatchesHaulerFamily(definition, "Tractor", "HLT-T", "Truck2-T");
    }

    internal static bool IsFlatbed(VehicleDefinition? definition)
    {
        return MatchesHaulerFamily(definition, "Flatbed", "HLT-L", "Truck2-L");
    }

    internal static bool IsHauler(VehicleDefinition? definition)
    {
        return IsTractor(definition) || IsFlatbed(definition);
    }

    private static bool MatchesHaulerFamily(VehicleDefinition? definition, string nameSuffix, string firstKey, string secondKey)
    {
        if (definition == null)
        {
            return false;
        }

        string name = definition.unitName ?? string.Empty;
        string key = definition.jsonKey ?? string.Empty;
        return name.EndsWith(nameSuffix, StringComparison.OrdinalIgnoreCase)
            || string.Equals(key, firstKey, StringComparison.OrdinalIgnoreCase)
            || string.Equals(key, secondKey, StringComparison.OrdinalIgnoreCase);
    }

    private static bool Matches(List<string> entries, UnitDefinition definition)
    {
        if (entries.Count == 0)
        {
            return false;
        }

        string jsonKey = definition.jsonKey ?? string.Empty;
        string code = definition.code ?? string.Empty;
        string unitName = definition.unitName ?? string.Empty;
        string label = CommanderGameAccess.GetUnitDefinitionLabel(definition);
        for (int i = 0; i < entries.Count; i++)
        {
            string entry = entries[i];
            if (entry.Length == 0)
            {
                continue;
            }

            if (EqualsIgnoreCase(entry, jsonKey)
                || EqualsIgnoreCase(entry, code)
                || EqualsIgnoreCase(entry, unitName)
                || EqualsIgnoreCase(entry, label))
            {
                return true;
            }
        }

        return false;
    }

    private static bool EqualsIgnoreCase(string first, string second)
    {
        return second.Length > 0 && string.Equals(first, second.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Loads the file on first use, writes the defaults when it does not exist, and re-reads it when the timestamp
    /// changes (checked at most every two seconds, so a per-frame caller stays cheap).
    /// </summary>
    private static void EnsureLoaded()
    {
        if (loaded && Time.unscaledTime < nextReloadCheckAt)
        {
            return;
        }

        nextReloadCheckAt = Time.unscaledTime + ReloadCheckIntervalSeconds;
        string path;
        try
        {
            path = FilePath;
        }
        catch (Exception exception)
        {
            if (!loaded)
            {
                // Without a config path the built-in lists are used.
                LoadDefaults();
                loaded = true;
                CommanderPlugin.Log.LogWarning($"Commander unit classes: config path unavailable: {exception.Message}");
            }

            return;
        }

        DateTime stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        if (loaded && path == loadedPath && stamp == loadedStamp)
        {
            return;
        }

        loadedPath = path;
        loadedStamp = stamp;
        loaded = true;
        loggedUnmatched.Clear();

        if (!File.Exists(path))
        {
            if (WriteDefaults(path))
            {
                loadedStamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : stamp;
            }

            LoadDefaults();
            return;
        }

        if (!TryReadFile(path, out List<string> fileTrailers, out List<string> fileContainers))
        {
            LoadDefaults();
            return;
        }

        trailers.Clear();
        trailers.AddRange(fileTrailers);
        containers.Clear();
        containers.AddRange(fileContainers);
        CommanderPlugin.Log.LogInfo(
            $"Commander unit classes: {trailers.Count} trailer(s), {containers.Count} container(s) from {FileName}.");
    }

    private static void LoadDefaults()
    {
        trailers.Clear();
        trailers.AddRange(DefaultTrailers);
        containers.Clear();
        containers.AddRange(DefaultContainers);
    }

    private static bool WriteDefaults(string path)
    {
        try
        {
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory!);
            }

            var builder = new System.Text.StringBuilder();
            builder.AppendLine("# Commander unit classes (M15): what a tractor pulls and what a flatbed carries.");
            builder.AppendLine("# Match is case-insensitive against the unit's jsonKey, code, name or label.");
            builder.AppendLine("# A unit may be in one list only; if it is in both, trailers wins.");
            builder.AppendLine("trailers:");
            foreach (string entry in DefaultTrailers)
            {
                builder.Append("  - ").AppendLine(entry);
            }

            builder.AppendLine("containers:");
            foreach (string entry in DefaultContainers)
            {
                builder.Append("  - ").AppendLine(entry);
            }

            File.WriteAllText(path, builder.ToString());
            return true;
        }
        catch (Exception exception)
        {
            CommanderPlugin.Log.LogWarning($"Commander unit classes: could not write {FileName}: {exception.Message}");
            return false;
        }
    }

    /// <summary>
    /// A tiny reader for the two-list document: comments (<c>#</c> at the start or after content), the two keys
    /// (<c>trailers:</c> / <c>containers:</c>) and <c>- item</c> lines. Anything else is ignored and logged once,
    /// because a real YAML parser is not worth a dependency for two lists.
    /// </summary>
    private static bool TryReadFile(string path, out List<string> fileTrailers, out List<string> fileContainers)
    {
        fileTrailers = new List<string>();
        fileContainers = new List<string>();
        string[] lines;
        try
        {
            lines = File.ReadAllLines(path);
        }
        catch (Exception exception)
        {
            CommanderPlugin.Log.LogWarning($"Commander unit classes: could not read {FileName}: {exception.Message}");
            return false;
        }

        List<string>? current = null;
        foreach (string rawLine in lines)
        {
            string line = StripComment(rawLine).TrimEnd();
            string trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (!char.IsWhiteSpace(line[0]))
            {
                // A top-level key.
                string key = trimmed.TrimEnd(':').Trim();
                if (string.Equals(key, TrailerKey, StringComparison.OrdinalIgnoreCase))
                {
                    current = fileTrailers;
                }
                else if (string.Equals(key, ContainerKey, StringComparison.OrdinalIgnoreCase))
                {
                    current = fileContainers;
                }
                else
                {
                    current = null;
                    CommanderPlugin.Log.LogWarning($"Commander unit classes: unknown key '{key}' ignored.");
                }

                continue;
            }

            if (current == null || !trimmed.StartsWith("-", StringComparison.Ordinal))
            {
                CommanderPlugin.Log.LogWarning($"Commander unit classes: line '{trimmed}' ignored.");
                continue;
            }

            string item = Unquote(trimmed.Substring(1).Trim());
            if (item.Length > 0)
            {
                current.Add(item);
            }
        }

        return true;
    }

    private static string StripComment(string line)
    {
        int comment = line.IndexOf('#');
        return comment < 0 ? line : line.Substring(0, comment);
    }

    private static string Unquote(string value)
    {
        if (value.Length >= 2
            && ((value[0] == '"' && value[value.Length - 1] == '"')
                || (value[0] == '\'' && value[value.Length - 1] == '\'')))
        {
            return value.Substring(1, value.Length - 2).Trim();
        }

        return value;
    }

    private static float nextUnmatchedLogAt;
    private static readonly List<VehicleDefinition> fleetScratch = new();

    /// <summary>
    /// Periodic check (called from the state tick): logs list entries that matched no vehicle of the faction so a
    /// YAML typo is visible, at most every few seconds and once per entry.
    /// </summary>
    internal static void TickUnmatchedEntries()
    {
        if (Time.unscaledTime < nextUnmatchedLogAt)
        {
            return;
        }

        nextUnmatchedLogAt = Time.unscaledTime + 5f;
        fleetScratch.Clear();
        CommanderGameAccess.CollectFactionVehicleDefinitions(fleetScratch);
        LogUnmatchedEntries(fleetScratch);
    }

    /// <summary>
    /// Logs the list entries that matched no vehicle definition of the mission, once per entry: a typo in the YAML
    /// should be visible instead of silently doing nothing (D53).
    /// </summary>
    internal static void LogUnmatchedEntries(List<VehicleDefinition> fleet)
    {
        EnsureLoaded();
        if (fleet == null || fleet.Count == 0)
        {
            return;
        }

        LogUnmatched(trailers, fleet);
        LogUnmatched(containers, fleet);
    }

    private static void LogUnmatched(List<string> entries, List<VehicleDefinition> fleet)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            string entry = entries[i];
            if (entry.Length == 0 || !loggedUnmatched.Add(entry))
            {
                continue;
            }

            bool matched = false;
            for (int j = 0; j < fleet.Count && !matched; j++)
            {
                VehicleDefinition definition = fleet[j];
                matched = EqualsIgnoreCase(entry, definition.jsonKey ?? string.Empty)
                    || EqualsIgnoreCase(entry, definition.code ?? string.Empty)
                    || EqualsIgnoreCase(entry, definition.unitName ?? string.Empty)
                    || EqualsIgnoreCase(entry, CommanderGameAccess.GetUnitDefinitionLabel(definition));
            }

            if (!matched)
            {
                CommanderPlugin.Log.LogWarning(
                    $"Commander unit classes: '{entry}' matches no vehicle in this mission (check {FileName}).");
            }
        }
    }
}
