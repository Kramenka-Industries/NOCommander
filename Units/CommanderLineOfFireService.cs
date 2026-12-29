using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Hover an enemy = line of fire (M11-C, schema): while the cursor is over a hostile unit and the selection holds a
/// commandable ground unit, a line is drawn from that unit to the enemy and a short reason line says whether it can
/// shoot. The four schema states:
///
/// <list type="bullet">
/// <item><description>solid white: in effective range with a clear line of sight;</description></item>
/// <item><description>transparent white: spotted but out of range;</description></item>
/// <item><description>dotted: line of sight blocked by terrain;</description></item>
/// <item><description>red: cannot shoot at all (no weapon station data, or no weapon that engages a ground
/// target).</description></item>
/// </list>
///
/// <para>Purely informational: the ranges come from the unit's own weapon stations
/// (<c>WeaponStation.WeaponInfo.targetRequirements.maxRange</c>), so no curated table is invented (D41). Client
/// side only, drawn over the battlefield like the order ghost.</para>
/// </summary>
internal static class CommanderLineOfFireService
{
    private const float LabelWidth = 260f;
    private const float LabelHeight = 24f;

    internal enum State
    {
        None = 0,
        CannotShoot = 1,
        OutOfRange = 2,
        Blocked = 3,
        Effective = 4,
    }

    private static Unit? shooter;
    private static Unit? target;
    private static State state = State.None;
    private static string reason = string.Empty;
    private static float rangeMeters;
    private static float distanceMeters;

    /// <summary>Per-frame: resolves the unit under the cursor and evaluates the line of fire.</summary>
    internal static void Tick(CommanderSelectionService? selectionService)
    {
        shooter = null;
        target = null;
        state = State.None;
        reason = string.Empty;

        if (selectionService == null || selectionService.SelectedUnits.Count == 0)
        {
            return;
        }

        Unit? hovered = ResolveHoveredHostile();
        if (hovered == null)
        {
            return;
        }

        target = hovered;
        shooter = PickShooter(selectionService.SelectedUnits);
        if (shooter == null)
        {
            target = null;
            return;
        }

        Evaluate(shooter, hovered);
    }

    private static Unit? ResolveHoveredHostile()
    {
        Vector2 mouse = Input.mousePosition;
        if (CommanderOverlayUi.Instance?.ContainsScreenPoint(mouse) == true)
        {
            return null;
        }

        return CommanderGameAccess.TryRaycastHostileUnit(mouse, CommanderGameAccess.GetLocalHq(), out Unit hostile)
            ? hostile
            : null;
    }

    private static Unit? PickShooter(IReadOnlyList<Unit> selected)
    {
        Unit? best = null;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < selected.Count; i++)
        {
            Unit unit = selected[i];
            if (unit == null || unit.disabled || unit is not GroundVehicle || !CommanderGameAccess.ShouldAllowCommanderMove(unit))
            {
                continue;
            }

            float distance = Vector3.Distance(unit.transform.position, Input.mousePosition);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = unit;
            }
        }

        return best;
    }

    /// <summary>The longest and shortest useful range of the unit's own weapons, 0 when none can engage.</summary>
    private static bool TryGetWeaponRange(Unit unit, out float minRange, out float maxRange)
    {
        minRange = float.MaxValue;
        maxRange = 0f;
        List<WeaponStation>? stations = unit.weaponStations;
        if (stations == null)
        {
            return false;
        }

        for (int i = 0; i < stations.Count; i++)
        {
            WeaponStation station = stations[i];
            WeaponInfo? info = station?.WeaponInfo;
            if (info == null)
            {
                continue;
            }

            TargetRequirements requirements = info.targetRequirements;
            if (requirements.maxRange <= 0f)
            {
                continue;
            }

            maxRange = Mathf.Max(maxRange, requirements.maxRange);
            if (requirements.minRange > 0f)
            {
                minRange = Mathf.Min(minRange, requirements.minRange);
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

    private static void Evaluate(Unit from, Unit to)
    {
        Vector3 origin = from.transform.position;
        Vector3 point = to.transform.position;
        distanceMeters = Vector3.Distance(origin, point);

        if (!TryGetWeaponRange(from, out float minRange, out rangeMeters))
        {
            state = State.CannotShoot;
            reason = "CANNOT SHOOT - no weapon can engage a ground target";
            return;
        }

        if (distanceMeters > rangeMeters)
        {
            state = State.OutOfRange;
            reason = $"OUT OF RANGE - {distanceMeters:0} m, max {rangeMeters:0} m";
            return;
        }

        if (distanceMeters < minRange)
        {
            state = State.CannotShoot;
            reason = $"TOO CLOSE - {distanceMeters:0} m, min {minRange:0} m";
            return;
        }

        bool blocked = Physics.Linecast(
            origin + Vector3.up * 2f,
            point + Vector3.up * 2f,
            out RaycastHit _,
            PhysicsLayers.StaticsMask,
            QueryTriggerInteraction.Ignore);
        if (blocked)
        {
            state = State.Blocked;
            reason = $"LINE OF SIGHT BLOCKED - {distanceMeters:0} m of {rangeMeters:0} m";
            return;
        }

        state = State.Effective;
        reason = $"IN RANGE - {distanceMeters:0} m of {rangeMeters:0} m";
    }

    /// <summary>Draws the line and the reason text. Called from the overlay draw pass.</summary>
    internal static void Draw()
    {
        if (state == State.None || shooter == null || target == null)
        {
            return;
        }

        Camera? camera = SceneSingleton<CameraStateManager>.i?.mainCamera;
        if (camera == null)
        {
            return;
        }

        CommanderUiTheme.Ensure();
        Color color = state switch
        {
            State.Effective => new Color(1f, 1f, 1f, 1f),
            State.OutOfRange => new Color(1f, 1f, 1f, 0.4f),
            State.Blocked => new Color(1f, 1f, 1f, 0.6f),
            _ => new Color(0.95f, 0.3f, 0.25f, 0.95f),
        };

        if (state == State.Blocked)
        {
            DrawDottedLine(camera, shooter.transform.position, target.transform.position, color);
        }
        else
        {
            DrawLine(camera, shooter.transform.position, target.transform.position, color);
        }

        Vector2 labelPoint = CommanderUiScale.ScreenToGui(Input.mousePosition);
        Rect label = new(labelPoint.x - LabelWidth * 0.5f, labelPoint.y + 18f, LabelWidth, LabelHeight);
        Color previous = GUI.color;
        GUI.color = color;
        GUI.Box(label, string.Empty, CommanderUiTheme.Panel);
        CommanderUiTheme.DrawFrame(label, 1f);
        GUI.color = previous;
        GUI.Label(label, reason, CommanderUiTheme.MutedLabel);
    }

    private static void DrawLine(Camera camera, Vector3 fromWorld, Vector3 toWorld, Color color)
    {
        Vector3 fromScreen = camera.WorldToScreenPoint(fromWorld);
        Vector3 toScreen = camera.WorldToScreenPoint(toWorld);
        if (fromScreen.z <= 0f || toScreen.z <= 0f)
        {
            return;
        }

        Vector2 from = CommanderUiScale.ScreenToGui(fromScreen);
        Vector2 to = CommanderUiScale.ScreenToGui(toScreen);
        DrawSegment(from, to, color);
    }

    private static void DrawDottedLine(Camera camera, Vector3 fromWorld, Vector3 toWorld, Color color)
    {
        const int dots = 14;
        Vector3 fromScreen = camera.WorldToScreenPoint(fromWorld);
        Vector3 toScreen = camera.WorldToScreenPoint(toWorld);
        if (fromScreen.z <= 0f || toScreen.z <= 0f)
        {
            return;
        }

        Vector2 from = CommanderUiScale.ScreenToGui(fromScreen);
        Vector2 to = CommanderUiScale.ScreenToGui(toScreen);
        for (int i = 0; i < dots; i += 2)
        {
            float start = i / (float)dots;
            float end = (i + 1) / (float)dots;
            DrawSegment(Vector2.Lerp(from, to, start), Vector2.Lerp(from, to, end), color);
        }
    }

    private static void DrawSegment(Vector2 from, Vector2 to, Color color)
    {
        if (!CommanderUiScale.IsFinite(from.x) || !CommanderUiScale.IsFinite(from.y)
            || !CommanderUiScale.IsFinite(to.x) || !CommanderUiScale.IsFinite(to.y))
        {
            return;
        }

        Vector2 delta = to - from;
        float length = delta.magnitude;
        if (length < 1f)
        {
            return;
        }

        float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
        if (!CommanderUiScale.IsFinite(angle))
        {
            return;
        }

        Matrix4x4 saved = GUI.matrix;
        Matrix4x4 rotated = saved * Matrix4x4.TRS(new Vector3(from.x, from.y, 0f), Quaternion.Euler(0f, 0f, angle), Vector3.one);
        if (!CommanderUiScale.IsFinite(rotated))
        {
            return;
        }

        Color previousColor = GUI.color;
        GUI.color = color;
        GUI.matrix = rotated;
        GUI.DrawTexture(new Rect(0f, -1f, length, 2f), CommanderUiTheme.BorderTexture);
        GUI.matrix = saved;
        GUI.color = previousColor;
    }
}
