using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

internal sealed class CommanderWorldMarkerRenderer
{
    private static readonly List<GlobalPosition> queuedWaypointScratch = new();
    private readonly CommanderSelectionService selectionService;
    private readonly CommanderMoveService moveService;
    private readonly CommanderSpawnService spawnService;

    internal CommanderWorldMarkerRenderer(
        CommanderSelectionService selectionService,
        CommanderMoveService moveService,
        CommanderSpawnService spawnService)
    {
        this.selectionService = selectionService;
        this.moveService = moveService;
        this.spawnService = spawnService;
    }

    internal void Draw()
    {
        if (Event.current.type != EventType.Repaint)
        {
            return;
        }

        Camera? camera = SceneSingleton<CameraStateManager>.i?.mainCamera;
        if (camera == null)
        {
            return;
        }

        for (int i = 0; i < selectionService.SelectedUnits.Count; i++)
        {
            Unit unit = selectionService.SelectedUnits[i];
            bool headDrawn = moveService.TryGetPlayerDestination(unit, out GlobalPosition destination);
            if (headDrawn)
            {
                DrawLineToDestination(camera, unit.transform.position, destination, new Color(0.2f, 0.85f, 0.82f, 0.4f), CommanderSettings.LineThickness);
                DrawMarker(camera, destination, "MOVE", new Color(0.2f, 0.85f, 0.82f, 0.9f));
            }

            DrawQueuedWaypoints(camera, unit, headDrawn);
        }

        if (spawnService.SelectedDepot != null && spawnService.TryGetSelectedRallyPoint(out GlobalPosition rallyPoint))
        {
            DrawMarker(camera, rallyPoint, "RALLY", new Color(0.95f, 0.78f, 0.22f, 0.9f));
        }

        // Order-confirmation markers (UI-3): RECYCLE, REINFORCE and any other short-lived order feedback.
        IReadOnlyList<CommanderOrderMarkerService.Marker> orderMarkers = CommanderOrderMarkerService.Active;
        for (int i = 0; i < orderMarkers.Count; i++)
        {
            CommanderOrderMarkerService.Marker marker = orderMarkers[i];
            if (marker.Source != null && !marker.Source.disabled)
            {
                Color line = marker.Color;
                line.a = 0.35f;
                DrawLineToDestination(camera, marker.Source.transform.position, marker.Position, line, CommanderSettings.LineThickness);
            }

            DrawMarker(camera, marker.Position, marker.Label, marker.Color);
        }
    }


    /// <summary>
    /// A unit's order queue (M11-A): the head is the order it is executing (drawn as MOVE when the host already has
    /// a destination for it, otherwise labelled here), the entries behind it are a numbered chain so a queued plan
    /// reads at a glance. Read from the synced state, so a client draws exactly what the host sees.
    /// </summary>
    private static void DrawQueuedWaypoints(Camera camera, Unit unit, bool headDrawn)
    {
        uint unitId = unit.persistentID.Id;
        if (unitId == 0u)
        {
            return;
        }

        CommanderOrderQueueService.CopyQueuedWaypoints(unitId, queuedWaypointScratch);
        if (queuedWaypointScratch.Count == 0)
        {
            return;
        }

        Color line = new(0.2f, 0.85f, 0.82f, 0.22f);
        if (!headDrawn)
        {
            DrawLineToDestination(
                camera,
                unit.transform.position,
                queuedWaypointScratch[0],
                new Color(0.2f, 0.85f, 0.82f, 0.4f),
                CommanderSettings.LineThickness);
            DrawMarker(camera, queuedWaypointScratch[0], "MOVE", new Color(0.2f, 0.85f, 0.82f, 0.9f));
        }

        Vector3 previousWorld = queuedWaypointScratch[0].ToLocalPosition();
        for (int i = 1; i < queuedWaypointScratch.Count; i++)
        {
            GlobalPosition waypoint = queuedWaypointScratch[i];
            Vector3 world = waypoint.ToLocalPosition();
            DrawWorldLine(camera, previousWorld, world, line, CommanderSettings.LineThickness);
            DrawMarker(camera, waypoint, (i + 1).ToString(), new Color(0.2f, 0.85f, 0.82f, 0.55f));
            previousWorld = world;
        }
    }

    private static void DrawMarker(Camera camera, GlobalPosition position, string label, Color color)
    {
        Vector3 world = position.ToLocalPosition();
        Vector3 screen = camera.WorldToScreenPoint(world);
        if (screen.z <= 0f || screen.x < 0f || screen.x > Screen.width || screen.y < 0f || screen.y > Screen.height)
        {
            return;
        }

        Vector2 guiPoint = CommanderUiScale.ScreenToGui(screen);
        GUIStyle style = CommanderUiTheme.Panel;
        float width = GetMarkerWidth(label, style, 60f);
        float height = GetMarkerHeight(label, style, width, 26f);
        Rect marker = new(guiPoint.x - width * 0.5f, guiPoint.y - height * 0.5f, width, height);
        Color previous = GUI.color;
        GUI.color = color;
        GUI.Box(marker, label, style);
        CommanderUiTheme.DrawFrame(marker, 1f);
        GUI.color = previous;
    }

    private static float GetMarkerWidth(string label, GUIStyle style, float minimumWidth)
    {
        return Mathf.Max(minimumWidth, style.CalcSize(new GUIContent(label)).x + 18f);
    }

    private static float GetMarkerHeight(string label, GUIStyle style, float width, float minimumHeight)
    {
        float contentWidth = Mathf.Max(1f, width - style.padding.horizontal);
        float calculatedHeight = style.CalcHeight(new GUIContent(label), contentWidth);
        return Mathf.Max(minimumHeight, calculatedHeight + 4f);
    }

    private static void DrawLineToDestination(Camera camera, Vector3 unitWorldPos, GlobalPosition destination, Color lineColor, float lineThickness)
    {
        DrawWorldLine(camera, unitWorldPos, destination.ToLocalPosition(), lineColor, lineThickness);
    }

    private static void DrawWorldLine(Camera camera, Vector3 unitWorldPos, Vector3 destWorld, Color lineColor, float lineThickness)
    {
        Vector3 unitScreen = camera.WorldToScreenPoint(unitWorldPos);
        Vector3 destScreen = camera.WorldToScreenPoint(destWorld);

        if (unitScreen.z <= 0f && destScreen.z <= 0f)
        {
            return;
        }

        // Convert screen coords to GUI space (Y-flipped, scaled)
        Vector2 unitGui = CommanderUiScale.ScreenToGui(unitScreen);
        Vector2 destGui = CommanderUiScale.ScreenToGui(destScreen);

        Color previous = GUI.color;
        GUI.color = lineColor;
        DrawGuiLine(unitGui, destGui, lineThickness);
        GUI.color = previous;
    }

    private static void DrawGuiLine(Vector2 from, Vector2 to, float thickness)
    {
        CommanderUiTheme.Ensure();
        if (!CommanderUiScale.IsFinite(from.x) || !CommanderUiScale.IsFinite(from.y)
            || !CommanderUiScale.IsFinite(to.x) || !CommanderUiScale.IsFinite(to.y))
        {
            return;
        }

        Vector2 delta = to - from;
        float length = delta.magnitude;
        if (length < 1f) return;

        float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
        if (!CommanderUiScale.IsFinite(angle))
        {
            return;
        }

        Matrix4x4 saved = GUI.matrix;
        Matrix4x4 rotation = Matrix4x4.TRS(
            new Vector3(from.x, from.y, 0f),
            Quaternion.Euler(0f, 0f, angle),
            Vector3.one);
        Matrix4x4 rotated = saved * rotation;
        if (!CommanderUiScale.IsFinite(rotated))
        {
            return;
        }

        GUI.matrix = rotated;
        GUI.DrawTexture(new Rect(0f, -thickness * 0.5f, length, thickness), CommanderUiTheme.BorderTexture);
        GUI.matrix = saved;
    }
}
