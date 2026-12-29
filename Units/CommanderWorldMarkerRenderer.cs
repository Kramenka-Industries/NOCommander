using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

internal sealed class CommanderWorldMarkerRenderer
{
    private static readonly List<CommanderOrderQueueService.QueuedWaypoint> queuedWaypointScratch = new();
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
            CommanderOrderQueueService.CopyQueuedWaypoints(unit.persistentID.Id, queuedWaypointScratch);
            bool hasQueue = queuedWaypointScratch.Count > 0;
            bool headIsMove = hasQueue && queuedWaypointScratch[0].Kind == (byte)CommanderOrderKind.Move;

            // The host's own destination map is the fastest MOVE marker; for every other order kind the queue
            // decides the label and colour, so the generic MOVE marker is not drawn on top of it.
            bool headDrawn = moveService.TryGetPlayerDestination(unit, out GlobalPosition destination);
            if (headDrawn && (!hasQueue || headIsMove))
            {
                DrawLineToDestination(camera, unit.transform.position, destination, new Color(0.2f, 0.85f, 0.82f, 0.4f), CommanderSettings.LineThickness);
                DrawMarker(camera, destination, "MOVE", new Color(0.2f, 0.85f, 0.82f, 0.9f));
            }

            if (hasQueue)
            {
                DrawQueuedWaypoints(camera, unit, headDrawn && headIsMove);
            }
        }

        if (spawnService.SelectedDepot != null && spawnService.TryGetSelectedRallyPoint(out GlobalPosition rallyPoint))
        {
            DrawMarker(camera, rallyPoint, "RALLY", new Color(0.95f, 0.78f, 0.22f, 0.9f));
        }

        DrawCarryIndicators(camera);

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
    /// The transport status tag above every hauler with an active carry (M17, O51): LOADING / UNLOADING with the
    /// progress percentage, or TOWING / CARRYING with the payload's name. Read from the synced state, so host and
    /// client show the same indicator.
    /// </summary>
    private static void DrawCarryIndicators(Camera camera)
    {
        CommanderState? state = CommanderStateService.LocalState;
        if (state == null || state.Carries.Count == 0)
        {
            return;
        }

        for (int i = 0; i < state.Carries.Count; i++)
        {
            CommanderCarryEntry carry = state.Carries[i];
            if (carry.HaulerUnitId == 0u
                || !new PersistentID { Id = carry.HaulerUnitId }.TryGetUnit(out Unit hauler)
                || hauler == null
                || hauler.disabled)
            {
                continue;
            }

            string name = string.IsNullOrEmpty(carry.PayloadName) ? "payload" : carry.PayloadName;
            string label;
            Color color;
            switch ((CommanderCarryStage)carry.Stage)
            {
                case CommanderCarryStage.Approaching:
                    label = $"LOAD  {name}";
                    color = new Color(0.5f, 0.9f, 0.55f, 0.9f);
                    break;
                case CommanderCarryStage.Loading:
                    label = $"LOADING  {name}  {Mathf.Clamp01(carry.Progress):P0}";
                    color = new Color(0.95f, 0.8f, 0.25f, 0.95f);
                    break;
                case CommanderCarryStage.Unloading:
                    label = $"UNLOADING  {name}  {Mathf.Clamp01(carry.Progress):P0}";
                    color = new Color(0.95f, 0.55f, 0.25f, 0.95f);
                    break;
                default:
                    label = carry.Mode == (byte)CommanderCarryMode.Container
                        ? $"CARRYING  {name}"
                        : $"TOWING  {name}";
                    color = new Color(0.55f, 0.85f, 0.95f, 0.9f);
                    break;
            }

            GlobalPosition tagPosition = (hauler.transform.position + Vector3.up * 7f).ToGlobalPosition();
            DrawMarker(camera, tagPosition, label, color);
        }
    }

    /// <summary>
    /// A unit's order queue (M11-A, M11-B): the head is labelled with its kind (MOVE / ATTACK / FIRE POS / MOVE FAST)
    /// - the host draws MOVE from its own destination map, every other kind and every client draw it here - and the
    /// entries behind it are a numbered chain so a queued plan reads at a glance. A FIRE POS entry also draws its
    /// area circle. Read from the synced state, so a client draws exactly what the host sees.
    /// </summary>
    private static void DrawQueuedWaypoints(Camera camera, Unit unit, bool headDrawn)
    {
        if (queuedWaypointScratch.Count == 0)
        {
            return;
        }

        Color line = new(0.2f, 0.85f, 0.82f, 0.22f);
        CommanderOrderQueueService.QueuedWaypoint head = queuedWaypointScratch[0];
        bool headMoved = head.Kind == (byte)CommanderOrderKind.Move;
        if (!headDrawn || !headMoved)
        {
            Color headColor = OrderColor(head.Kind, 0.9f);
            DrawLineToDestination(camera, unit.transform.position, head.Position, new Color(headColor.r, headColor.g, headColor.b, 0.4f), CommanderSettings.LineThickness);
            DrawMarker(camera, head.Position, CommanderOrderQueueService.OrderKindLabel(head.Kind), headColor);
        }

        DrawAreaCircle(camera, head);

        Vector3 previousWorld = head.Position.ToLocalPosition();
        for (int i = 1; i < queuedWaypointScratch.Count; i++)
        {
            CommanderOrderQueueService.QueuedWaypoint waypoint = queuedWaypointScratch[i];
            Vector3 world = waypoint.Position.ToLocalPosition();
            DrawWorldLine(camera, previousWorld, world, line, CommanderSettings.LineThickness);
            DrawMarker(camera, waypoint.Position, (i + 1).ToString(), OrderColor(waypoint.Kind, 0.55f));
            DrawAreaCircle(camera, waypoint);
            previousWorld = world;
        }
    }

    /// <summary>The colour an order kind is drawn in, so ATTACK, FIRE POS, MOVE FAST, FAST ATTACK and REVERSE read differently.</summary>
    private static Color OrderColor(byte kind, float alpha)
    {
        return kind switch
        {
            (byte)CommanderOrderKind.Attack => new Color(0.95f, 0.45f, 0.25f, alpha),
            (byte)CommanderOrderKind.FirePos => new Color(0.95f, 0.8f, 0.25f, alpha),
            (byte)CommanderOrderKind.MoveFast => new Color(0.45f, 0.9f, 0.5f, alpha),
            (byte)CommanderOrderKind.FastAttack => new Color(0.85f, 0.75f, 0.3f, alpha),
            (byte)CommanderOrderKind.Reverse => new Color(0.5f, 0.65f, 0.95f, alpha),
            (byte)CommanderOrderKind.Load => new Color(0.5f, 0.9f, 0.55f, alpha),
            (byte)CommanderOrderKind.Unload => new Color(0.95f, 0.7f, 0.3f, alpha),
            _ => new Color(0.2f, 0.85f, 0.82f, alpha),
        };
    }

    /// <summary>Draws the designated area of a FIRE POS order as a circle on the ground plane.</summary>
    private static void DrawAreaCircle(Camera camera, CommanderOrderQueueService.QueuedWaypoint waypoint)
    {
        if (waypoint.Kind != (byte)CommanderOrderKind.FirePos || waypoint.Radius <= 0f)
        {
            return;
        }

        const int segments = 32;
        Vector3 centre = waypoint.Position.ToLocalPosition();
        Color color = OrderColor(waypoint.Kind, 0.35f);
        Vector3 previous = default;
        for (int i = 0; i <= segments; i++)
        {
            float angle = 2f * Mathf.PI * i / segments;
            Vector3 point = new(centre.x + Mathf.Cos(angle) * waypoint.Radius, centre.y, centre.z + Mathf.Sin(angle) * waypoint.Radius);
            if (i > 0)
            {
                DrawWorldLine(camera, previous, point, color, CommanderSettings.LineThickness);
            }

            previous = point;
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
