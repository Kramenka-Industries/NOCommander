using UnityEngine;

namespace NuclearOptionCommander;

internal static class CommanderUiScale
{
    private const float BaselineScale = 1.5f;
    private static int lastScreenWidth;
    private static int lastScreenHeight;

    internal static float DisplayScale => CommanderSettings.UiScale;

    /// <summary>
    /// The HUD scale: the automatic resolution preset times the player's <c>HudScale</c> multiplier
    /// (<see cref="CommanderSettings.HudScale"/>, default 2). The HUD panels and their text are drawn through this
    /// one <c>GUI.matrix</c> scale, so the text grows with the panels and there is no separate text scale.
    /// </summary>
    internal static float Scale => Sanitize(DisplayScale * Mathf.Max(0.25f, CommanderSettings.HudScale) / BaselineScale);
    internal static float Width => Screen.width / Scale;
    internal static float Height => Screen.height / Scale;

    /// <summary>
    /// The map's own scale: the resolution preset only, without <c>HudScale</c>. The movable tactical map was sized
    /// for the preset and is not part of the scaled HUD - scaling it made it swallow the screen.
    /// </summary>
    internal static float MapScale => Sanitize(DisplayScale / BaselineScale);
    internal static float MapWidth => Screen.width / MapScale;
    internal static float MapHeight => Screen.height / MapScale;

    internal static void ApplyResolutionPreset()
    {
        lastScreenWidth = Screen.width;
        lastScreenHeight = Screen.height;
        CommanderSettings.UiScale = Screen.height <= 1200 ? 1f : Screen.height <= 1600 ? 1.25f : 1.5f;
    }

    internal static void RefreshResolutionPreset()
    {
        if (Screen.width != lastScreenWidth || Screen.height != lastScreenHeight)
        {
            ApplyResolutionPreset();
        }
    }

    internal static Matrix4x4 Begin()
    {
        Matrix4x4 previous = GUI.matrix;
        AssignScaled(previous, Scale);
        return previous;
    }

    /// <summary>Starts the map's own matrix block, at <see cref="MapScale"/>.</summary>
    internal static Matrix4x4 BeginMap()
    {
        Matrix4x4 previous = GUI.matrix;
        AssignScaled(previous, MapScale);
        return previous;
    }

    /// <summary>
    /// Sets <c>GUI.matrix</c> to <paramref name="previous"/> scaled, but never to something Unity will reject with
    /// "Ignoring invalid matrix ... Did you scale by 0 on Z-axis?": a non-finite scale (or a non-finite base matrix)
    /// leaves the matrix untouched.
    /// </summary>
    internal static void AssignScaled(Matrix4x4 previous, float scale)
    {
        if (!IsFinite(scale) || scale <= 0.0001f)
        {
            return;
        }

        Matrix4x4 scaled = previous * Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        if (IsFinite(scaled))
        {
            GUI.matrix = scaled;
        }
    }

    /// <summary>Guard for a matrix Unity's IMGUI would refuse: every entry finite and the Z scale non-zero.</summary>
    internal static bool IsFinite(Matrix4x4 matrix)
    {
        return IsFinite(matrix.m00) && IsFinite(matrix.m01) && IsFinite(matrix.m02) && IsFinite(matrix.m03)
            && IsFinite(matrix.m10) && IsFinite(matrix.m11) && IsFinite(matrix.m12) && IsFinite(matrix.m13)
            && IsFinite(matrix.m20) && IsFinite(matrix.m21) && IsFinite(matrix.m22) && IsFinite(matrix.m23)
            && Mathf.Abs(matrix.m22) > 0.00001f;
    }

    internal static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    private static float Sanitize(float scale)
    {
        return IsFinite(scale) && scale > 0.0001f ? scale : 1f;
    }

    internal static void End(Matrix4x4 previous)
    {
        GUI.matrix = previous;
    }

    internal static Vector2 ScreenToGui(Vector2 screenPoint)
    {
        return new Vector2(screenPoint.x / Scale, (Screen.height - screenPoint.y) / Scale);
    }

    /// <summary>The same two conversions in map space (no <c>HudScale</c>).</summary>
    internal static Vector2 ScreenToMapGui(Vector2 screenPoint)
    {
        return new Vector2(screenPoint.x / MapScale, (Screen.height - screenPoint.y) / MapScale);
    }

    internal static Vector2 MapGuiToScreen(Vector2 guiPoint)
    {
        return new Vector2(guiPoint.x * MapScale, Screen.height - guiPoint.y * MapScale);
    }
}
