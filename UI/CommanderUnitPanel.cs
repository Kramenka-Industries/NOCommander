using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The unit information panel (M11-D, O12, schema "Unit Information Panel"): press `I` on a selected unit - or on the
/// enemy under the cursor - for its data sheet, with the schema's colour bands (red poor, orange average, green
/// good, blue excellent).
///
/// <para><b>Game data only</b> (D41): every number comes from the unit's own <c>UnitDefinition</c>, its weapon
/// stations (<see cref="CommanderWeaponReader"/>) or a real field on the vehicle. A field the game does not have is
/// not drawn at all - no curated table, no estimates. The M11-D inventory found: weapons (name, min/max range,
/// altitude band, rate of fire, AP/HE, hit probability, armour effectiveness, velocity), armour tier, damage and
/// impact tolerance, manpower, mass, size (length/width/height), optics (visible range, radar size, RCS), road and
/// off-road top speed (the <c>GroundVehicle</c> fields), category, type role and cost. The schema also asks for
/// per-target-class ranges, suppression, stabiliser, autonomy, fuel and year: the game exposes none of those, so
/// they are absent rather than invented.</para>
///
/// <para>Client side only: it reads the local game objects, so host and client see the same sheet and nothing goes
/// on the wire.</para>
/// </summary>
internal sealed class CommanderUnitPanel
{
    private const float PanelWidth = 430f;
    private const float RowHeight = 18f;
    private const float Pad = 10f;
    private const float BandWidth = 46f;

    /// <summary>Road and off-road top speed live on the vehicle, not the definition (read once).</summary>
    private static readonly FieldInfo? TopSpeedOnRoadField = AccessTools.Field(typeof(GroundVehicle), "topSpeedOnroad");
    private static readonly FieldInfo? TopSpeedOffRoadField = AccessTools.Field(typeof(GroundVehicle), "topSpeedOffroad");

    private readonly List<CommanderWeaponReader.WeaponRow> weapons = new();
    private readonly List<VehicleDefinition> roster = new();
    private readonly StringBuilder builder = new();

    private Unit? target;
    private bool visible;

    /// <summary>True while the panel is open (the key toggles it, so the state is readable for hints).</summary>
    internal bool Visible => visible;

    internal Unit? Target => visible ? target : null;

    /// <summary>
    /// Called on the `I` key: opens the sheet for the focused selection, or for the enemy under the cursor when
    /// nothing friendly is selected. Pressing `I` again (or the unit dying) closes it.
    /// </summary>
    internal void Toggle(CommanderSelectionService? selectionService)
    {
        if (visible)
        {
            visible = false;
            target = null;
            return;
        }

        Unit? focused = selectionService?.FocusedSelection;
        if (focused == null || focused.disabled)
        {
            focused = CommanderLineOfFireService.HoveredHostile;
        }

        if (focused == null || focused.disabled)
        {
            return;
        }

        target = focused;
        visible = true;
    }

    internal void Close()
    {
        visible = false;
        target = null;
    }

    internal void Tick()
    {
        if (visible && (target == null || target.disabled))
        {
            Close();
        }
    }

    /// <summary>Draws the sheet; <paramref name="leftInset"/> is how far right the build sidebar pushes it.</summary>
    internal void Draw(float leftInset)
    {
        if (!visible || target == null || target.disabled)
        {
            return;
        }

        UnitDefinition? definition = target.definition;
        if (definition == null)
        {
            return;
        }

        CommanderUiTheme.Ensure();
        CommanderWeaponReader.CollectWeapons(target, weapons);
        roster.Clear();
        CommanderGameAccess.CollectFactionVehicleDefinitions(roster);

        // Left column, under the top bar: the tactical map owns the right-hand corner and the selection card the
        // bottom-left, so the sheet sits beside the build sidebar (and steps right of it while that is open).
        float left = CommanderHudLayout.Margin + leftInset;

        float height = MeasureHeight();
        Rect panel = CommanderUiTheme.ClampWindow(new Rect(left, CommanderHudLayout.TopBarHeight + CommanderHudLayout.Margin, PanelWidth, height));
        GUI.Box(panel, string.Empty, CommanderUiTheme.Panel);

        float x = panel.x + Pad;
        float width = panel.width - Pad * 2f;
        float y = panel.y + Pad;

        // Header: identity and the two live values (health, ammo) that are not definition data.
        GUI.Label(new Rect(x, y, width, 22f), CommanderGameAccess.GetUnitLabel(target).ToUpperInvariant(), CommanderUiTheme.Header);
        y += 24f;

        builder.Clear();
        builder.Append(CommanderGameAccess.GetVehicleCategoryLabel(definition as VehicleDefinition));
        string code = definition.code;
        if (!string.IsNullOrEmpty(code))
        {
            builder.Append("  |  ").Append(code);
        }

        builder.Append("  |  ").Append(definition.value.ToString("0.#")).Append(" value");
        GUI.Label(new Rect(x, y, width, RowHeight), builder.ToString(), CommanderUiTheme.MutedLabel);
        y += RowHeight + 2f;

        DrawStatRow(x, y, width, "Health", CommanderSelectionCard.HealthFraction(target) * 100f, "%", 0f, 100f);
        y += RowHeight;
        DrawStatRow(x, y, width, "Ammo", CommanderSelectionCard.AmmoFraction(target) * 100f, "%", 0f, 100f);
        y += RowHeight + 6f;

        // Weapons: one block per distinct weapon, the numbers the weapon definition really carries.
        GUI.Label(new Rect(x, y, width, RowHeight), "WEAPONS", CommanderUiTheme.Header);
        y += RowHeight + 2f;
        if (weapons.Count == 0)
        {
            GUI.Label(new Rect(x, y, width, RowHeight), "No weapon stations.", CommanderUiTheme.MutedLabel);
            y += RowHeight;
        }

        for (int i = 0; i < weapons.Count; i++)
        {
            y = DrawWeapon(x, y, width, weapons[i]);
        }

        y += 6f;
        GUI.Label(new Rect(x, y, width, RowHeight), "PLATFORM", CommanderUiTheme.Header);
        y += RowHeight + 2f;

        DrawStatRow(x, y, width, "Armour tier", definition.armorTier, string.Empty, 0f, 10f);
        y += RowHeight;
        DrawStatRow(x, y, width, "Damage tolerance", definition.damageTolerance, string.Empty, 0f, RosterMax(static d => d.damageTolerance));
        y += RowHeight;
        DrawStatRow(x, y, width, "Impact tolerance", definition.impactTolerance, string.Empty, 0f, RosterMax(static d => d.impactTolerance));
        y += RowHeight;
        DrawStatRow(x, y, width, "Manpower", definition.manpower, string.Empty, 0f, RosterMax(static d => d.manpower));
        y += RowHeight;
        DrawStatRow(x, y, width, "Mass", definition.mass, " t", 0f, RosterMax(static d => d.mass));
        y += RowHeight;

        float length = definition.length;
        float widthMeters = definition.width;
        float heightMeters = definition.height;
        if (length > 0f || widthMeters > 0f || heightMeters > 0f)
        {
            builder.Clear();
            builder.Append("Size  ").Append(length.ToString("0.#")).Append(" x ")
                .Append(widthMeters.ToString("0.#")).Append(" x ").Append(heightMeters.ToString("0.#")).Append(" m");
            GUI.Label(new Rect(x, y, width, RowHeight), builder.ToString(), CommanderUiTheme.Label);
            y += RowHeight;
        }

        DrawStatRow(x, y, width, "Visible range", definition.visibleRange, " m", 0f, RosterMax(static d => d.visibleRange));
        y += RowHeight;
        DrawStatRow(x, y, width, "Radar size", definition.radarSize, string.Empty, 0f, RosterMax(static d => d.radarSize));
        y += RowHeight;
        DrawStatRow(x, y, width, "RCS", target.RCS, string.Empty, 0f, 5f);
        y += RowHeight;

        if (target is GroundVehicle vehicle && TryGetTopSpeeds(vehicle, out float onRoad, out float offRoad))
        {
            DrawStatRow(x, y, width, "Road speed", onRoad * 3.6f, " km/h", 0f, RosterMaxSpeed(true));
            y += RowHeight;
            DrawStatRow(x, y, width, "Off-road speed", offRoad * 3.6f, " km/h", 0f, RosterMaxSpeed(false));
            y += RowHeight;
        }
        else if (target.GetTopSpeed() > 0f)
        {
            DrawStatRow(x, y, width, "Top speed", target.GetTopSpeed() * 3.6f, " km/h", 0f, 200f);
            y += RowHeight;
        }

        DrawStatRow(x, y, width, "Current speed", target.speed * 3.6f, " km/h", 0f, 200f);
        y += RowHeight;

        GUI.Label(
            new Rect(x, y, width, RowHeight),
            "I or ESC closes. Only fields the game's own data exposes are shown.",
            CommanderUiTheme.MutedLabel);
    }

    private float DrawWeapon(float x, float y, float width, CommanderWeaponReader.WeaponRow weapon)
    {
        GUI.Label(new Rect(x, y, width, RowHeight), weapon.Name, CommanderUiTheme.Label);
        y += RowHeight;

        builder.Clear();
        builder.Append("Range  ").Append(weapon.MinRange > 0f ? $"{weapon.MinRange:0}-{weapon.MaxRange:0} m" : $"{weapon.MaxRange:0} m");
        if (weapon.MaxAltitude > 0f)
        {
            builder.Append("  |  alt ").Append(weapon.MinAltitude.ToString("0")).Append('-').Append(weapon.MaxAltitude.ToString("0")).Append(" m");
        }

        if (weapon.RequiresLineOfSight)
        {
            builder.Append("  |  needs LOS");
        }

        GUI.Label(new Rect(x + 8f, y, width - 8f, RowHeight), builder.ToString(), CommanderUiTheme.MutedLabel);
        y += RowHeight;

        builder.Clear();
        if (weapon.FireInterval > 0f)
        {
            builder.Append("ROF ").Append((1f / weapon.FireInterval).ToString("0.#")).Append("/s");
        }

        if (weapon.PierceDamage > 0f)
        {
            builder.Append("  |  AP ").Append(weapon.PierceDamage.ToString("0.#"));
        }

        if (weapon.BlastDamage > 0f)
        {
            builder.Append("  |  HE ").Append(weapon.BlastDamage.ToString("0.#"));
        }

        if (weapon.HitProbability > 0f)
        {
            builder.Append("  |  Pk ").Append(weapon.HitProbability.ToString("0.##"));
        }

        if (builder.Length > 0)
        {
            GUI.Label(new Rect(x + 8f, y, width - 8f, RowHeight), builder.ToString(), CommanderUiTheme.MutedLabel);
            y += RowHeight;
        }

        return y + 4f;
    }

    /// <summary>
    /// One stat row: label, value, and a colour band derived from where the value sits between the roster's low and
    /// high (schema: red poor, orange average, green good, blue excellent). Relative to the faction's own vehicles,
    /// so the band is honest rather than a hard-coded threshold.
    /// </summary>
    private void DrawStatRow(float x, float y, float width, string label, float value, string suffix, float min, float max)
    {
        GUI.Label(new Rect(x, y, width - BandWidth - 70f, RowHeight), label, CommanderUiTheme.MutedLabel);
        string text = $"{value:0.#}{suffix}";
        GUI.Label(new Rect(x + width - BandWidth - 70f, y, 70f, RowHeight), text, CommanderUiTheme.Label);

        Color band = BandFor(value, min, max);
        Rect badge = new(x + width - BandWidth, y + 2f, BandWidth - 4f, RowHeight - 4f);
        Color previous = GUI.color;
        GUI.color = band;
        GUI.DrawTexture(badge, CommanderUiTheme.BorderTexture);
        GUI.color = previous;
    }

    /// <summary>The schema's four bands from the normalised position of a value inside its expected range.</summary>
    private static Color BandFor(float value, float min, float max)
    {
        float span = max - min;
        float normalized = span > 0.0001f ? Mathf.Clamp01((value - min) / span) : 0.5f;
        return normalized switch
        {
            < 0.25f => new Color(0.85f, 0.3f, 0.25f, 0.9f),
            < 0.5f => new Color(0.9f, 0.6f, 0.2f, 0.9f),
            < 0.75f => new Color(0.4f, 0.8f, 0.45f, 0.9f),
            _ => new Color(0.35f, 0.6f, 0.95f, 0.9f),
        };
    }

    /// <summary>The roster's highest value of one stat, as the band's upper end.</summary>
    private float RosterMax(System.Func<UnitDefinition, float> selector)
    {
        float best = 0f;
        for (int i = 0; i < roster.Count; i++)
        {
            float value = selector(roster[i]);
            if (value > best)
            {
                best = value;
            }
        }

        return best > 0f ? best : 1f;
    }

    /// <summary>
    /// The band's upper end for a speed: the fastest vehicle of the roster, read from the prefab's own
    /// <c>topSpeedOnroad</c>/<c>topSpeedOffroad</c> (the definition itself states no speed).
    /// </summary>
    private float RosterMaxSpeed(bool onRoad)
    {
        FieldInfo? field = onRoad ? TopSpeedOnRoadField : TopSpeedOffRoadField;
        float best = 0f;
        for (int i = 0; i < roster.Count && field != null; i++)
        {
            GameObject? prefab = roster[i].unitPrefab;
            GroundVehicle? vehicle = prefab != null ? prefab.GetComponent<GroundVehicle>() : null;
            if (vehicle != null && field.GetValue(vehicle) is float speed)
            {
                best = Mathf.Max(best, speed * 3.6f);
            }
        }

        return best > 0f ? best : 1f;
    }

    private bool TryGetTopSpeeds(GroundVehicle vehicle, out float onRoad, out float offRoad)
    {
        onRoad = TopSpeedOnRoadField?.GetValue(vehicle) is float road ? road : 0f;
        offRoad = TopSpeedOffRoadField?.GetValue(vehicle) is float offroad ? offroad : 0f;
        return onRoad > 0f || offRoad > 0f;
    }

    private float MeasureHeight()
    {
        float height = Pad * 2f + 24f + RowHeight + 2f + RowHeight * 2f + 6f + RowHeight + 2f;
        height += Mathf.Max(1, weapons.Count) * (RowHeight * 3f + 4f);
        height += 6f + RowHeight + 2f + RowHeight * 7f + RowHeight + RowHeight + 2f;
        return height;
    }
}
