using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The target-click step of the console orders ATTACK, FIRE POS, MOVE FAST, FAST ATTACK, REVERSE, LOAD and
/// UNLOAD (M11-B, D40/U15, M17/O51):
/// the player presses the order's key (or its card cell), the cursor becomes the order's target - a point, or a
/// fixed-size area for FIRE POS - and a fresh <b>right click</b> sends it. The right button is the order button
/// (D50, M12-A): left keeps selecting, right issues the order, ESC cancels the pick, and pressing the order's key or
/// cell again cancels it too. The click that arms the mode can never be the confirming one (U16 discipline: the
/// confirm needs a fresh right press after the mode began).
/// Client-side only: the order itself travels as a <c>QueueOrder</c> intent and the server resolves and queues it.
/// </summary>
internal sealed class CommanderOrderTargetService
{
    /// <summary>
    /// Area radius of a FIRE POS order, in metres. Fixed: the wheel sizes nothing (M11-F, owner report - the wheel
    /// is the camera zoom and a player-sized area is not supported).
    /// </summary>
    private const float AreaRadiusMeters = 80f;

    private readonly CommanderSelectionService selectionService;
    private readonly List<uint> unitIds = new();
    private CommanderOrderKind pendingKind;
    private bool clickArmed;

    internal static CommanderOrderTargetService? Instance { get; private set; }

    internal CommanderOrderTargetService(CommanderSelectionService selectionService)
    {
        this.selectionService = selectionService;
        Instance = this;
    }

    /// <summary>True while the player is picking the target of a console order.</summary>
    internal bool IsAwaitingTarget => pendingKind != 0;

    internal CommanderOrderKind PendingKind => pendingKind;

    /// <summary>True once the right button was pressed after the mode began (the left click that picked the card must not send).</summary>
    internal bool ClickArmed => clickArmed;

    /// <summary>Area radius of a FIRE POS order in metres; 0 for the point orders.</summary>
    internal float AreaRadius { get; private set; }

    internal bool HasPoint { get; private set; }

    internal GlobalPosition Point { get; private set; }

    /// <summary>The payload unit a LOAD pick points at (M17, O51); 0 for every other order.</summary>
    internal uint TargetUnitId { get; private set; }

    internal string TargetName { get; private set; } = string.Empty;

    /// <summary>Begins (or switches) the target-click mode for one console order.</summary>
    /// <summary>
    /// The card cell / hotkey of an order (M12-A): arms the target mode, or cancels it when that order is already
    /// waiting for its point - the cell stays lit while it is the pending one, so pressing it again is the obvious
    /// way to take it back.
    /// </summary>
    internal void Toggle(CommanderOrderKind kind)
    {
        if (kind == 0)
        {
            return;
        }

        if (pendingKind == kind)
        {
            Cancel();
            return;
        }

        Begin(kind);
    }

    internal void Begin(CommanderOrderKind kind)
    {
        if (kind == 0)
        {
            return;
        }

        pendingKind = kind;
        clickArmed = false;
        HasPoint = false;
        TargetUnitId = 0u;
        TargetName = string.Empty;
        AreaRadius = kind == CommanderOrderKind.FirePos ? AreaRadiusMeters : 0f;
    }

    internal void Cancel()
    {
        pendingKind = 0;
        clickArmed = false;
        HasPoint = false;
        TargetUnitId = 0u;
        TargetName = string.Empty;
        AreaRadius = 0f;
    }

    /// <summary>Follows the cursor while a target is being picked: arms the confirm click and raycasts the ground point.</summary>
    internal void Tick()
    {
        if (!IsAwaitingTarget)
        {
            clickArmed = false;
            HasPoint = false;
            return;
        }

        if (CommanderShortcutInput.IsDown(CommanderSettings.SecondaryAction))
        {
            clickArmed = true;
        }

        if (pendingKind == CommanderOrderKind.Load)
        {
            // LOAD picks a friendly trailer or container under the cursor, not a ground point (M17, O51).
            TargetUnitId = 0u;
            TargetName = string.Empty;
            CommanderMobileEmplacementService? emplacement = CommanderMobileEmplacementService.Instance;
            Unit? payloadUnit = null;
            HasPoint = emplacement != null
                && CommanderGameAccess.TryRaycastFriendlyUnit(Input.mousePosition, CommanderGameAccess.GetLocalHq(), out payloadUnit)
                && payloadUnit != null
                && emplacement.IsMoveablePayload(payloadUnit);
            if (HasPoint && payloadUnit != null)
            {
                TargetUnitId = payloadUnit.persistentID.Id;
                TargetName = CommanderGameAccess.GetUnitLabel(payloadUnit);
                Point = payloadUnit.transform.GlobalPosition();
            }

            return;
        }

        // The cursor may be over the world or over a map (M12-B): the resolver hands back the map point there.
        HasPoint = CommanderGameAccess.TryResolveOrderPoint(Input.mousePosition, out GlobalPosition point);
        if (HasPoint)
        {
            Point = point;
        }
    }

    /// <summary>
    /// Right click while awaiting a target: send the order for the current selection. The unit list is read at
    /// confirm time, so the selection frozen by the mode is exactly what gets the order.
    /// </summary>
    internal bool TryConfirmFromScreen(Vector2 screenPosition)
    {
        if (!IsAwaitingTarget || !clickArmed)
        {
            return false;
        }

        uint loadTargetId = 0u;
        GlobalPosition groundPoint;
        if (pendingKind == CommanderOrderKind.Load)
        {
            CommanderMobileEmplacementService? emplacement = CommanderMobileEmplacementService.Instance;
            if (emplacement == null
                || !CommanderGameAccess.TryRaycastFriendlyUnit(screenPosition, CommanderGameAccess.GetLocalHq(), out Unit payloadUnit)
                || payloadUnit is not GroundVehicle payload
                || !emplacement.IsMoveablePayload(payload))
            {
                return false;
            }

            loadTargetId = payload.persistentID.Id;
            groundPoint = payload.transform.GlobalPosition();
        }
        else if (!CommanderGameAccess.TryResolveOrderPoint(screenPosition, out groundPoint))
        {
            return false;
        }

        unitIds.Clear();
        bool groundOrder = pendingKind != CommanderOrderKind.Move;
        for (int i = 0; i < selectionService.SelectedUnits.Count; i++)
        {
            Unit unit = selectionService.SelectedUnits[i];
            if (unit == null || unit.disabled || !CommanderGameAccess.ShouldAllowCommanderMove(unit))
            {
                continue;
            }

            if (groundOrder && unit is not GroundVehicle)
            {
                continue;
            }

            uint unitId = unit.persistentID.Id;
            if (unitId != 0u && !unitIds.Contains(unitId))
            {
                unitIds.Add(unitId);
            }
        }

        if (unitIds.Count == 0)
        {
            return false;
        }

        CommanderOrderKind kind = pendingKind;
        float radius = AreaRadius;
        bool append = CommanderShortcutInput.IsPressed(CommanderSettings.AddToSelection);
        clickArmed = false;
        Cancel();

        CommanderStateService.RequestQueueOrder(
            unitIds,
            kind,
            groundPoint,
            true,
            default,
            false,
            append,
            radius,
            loadTargetId);
        return true;
    }

    /// <summary>Draws the target ghost: a point marker, or the FIRE POS area circle with its radius.</summary>
    internal void DrawGhost()
    {
        if (!IsAwaitingTarget)
        {
            return;
        }

        Camera? camera = SceneSingleton<CameraStateManager>.i?.mainCamera;
        CommanderUiTheme.Ensure();

        string name = CommanderOrderQueueService.OrderKindLabel((byte)pendingKind);
        string label;
        if (!HasPoint)
        {
            label = pendingKind == CommanderOrderKind.Load
                ? "LOAD  |  AIM AT A TRAILER OR CONTAINER"
                : "AIM AT THE GROUND";
        }
        else if (pendingKind == CommanderOrderKind.FirePos)
        {
            label = $"{name}  {AreaRadius:0} m  |  RMB send  ESC cancel  SHIFT queues";
        }
        else if (pendingKind == CommanderOrderKind.Load)
        {
            label = $"LOAD {TargetName}  |  RMB send  ESC cancel  SHIFT queues";
        }
        else if (pendingKind == CommanderOrderKind.Unload)
        {
            label = "UNLOAD  |  RMB drop point  ESC cancel  SHIFT queues";
        }
        else
        {
            label = $"{name}  |  RMB send  ESC cancel  SHIFT queues";
        }

        Color color = pendingKind switch
        {
            CommanderOrderKind.Attack => new Color(0.95f, 0.45f, 0.25f, 0.95f),
            CommanderOrderKind.FirePos => new Color(0.95f, 0.8f, 0.25f, 0.95f),
            CommanderOrderKind.FastAttack => new Color(0.85f, 0.75f, 0.3f, 0.95f),
            CommanderOrderKind.Reverse => new Color(0.5f, 0.65f, 0.95f, 0.95f),
            CommanderOrderKind.Load => new Color(0.5f, 0.9f, 0.55f, 0.95f),
            CommanderOrderKind.Unload => new Color(0.95f, 0.7f, 0.3f, 0.95f),
            _ => new Color(0.45f, 0.9f, 0.5f, 0.95f),
        };

        Vector2 labelPoint;
        if (camera != null && HasPoint)
        {
            if (pendingKind == CommanderOrderKind.FirePos)
            {
                DrawAreaCircle(camera, Point.ToLocalPosition(), AreaRadius, color);
            }

            Vector3 screen = camera.WorldToScreenPoint(Point.ToLocalPosition());
            labelPoint = screen.z > 0f ? CommanderUiScale.ScreenToGui(screen) : CommanderUiScale.ScreenToGui(Input.mousePosition);
            labelPoint.y -= pendingKind == CommanderOrderKind.FirePos ? 46f : 26f;
        }
        else
        {
            labelPoint = CommanderUiScale.ScreenToGui(Input.mousePosition);
        }

        GUIStyle style = CommanderUiTheme.MutedLabel;
        float width = Mathf.Max(160f, style.CalcSize(new GUIContent(label)).x + 16f);
        Rect marker = new(labelPoint.x - width * 0.5f, labelPoint.y - 12f, width, 24f);
        Color previous = GUI.color;
        GUI.color = color;
        GUI.Box(marker, string.Empty, CommanderUiTheme.Panel);
        CommanderUiTheme.DrawFrame(marker, 1f);
        GUI.color = previous;
        GUI.Label(marker, label, CommanderUiTheme.MutedLabel);
    }

    /// <summary>The designated area drawn as a ring of screen-space segments on the ground plane.</summary>
    private static void DrawAreaCircle(Camera camera, Vector3 centre, float radius, Color color)
    {
        const int segments = 40;
        Vector3 previous = default;
        bool hasPrevious = false;
        for (int i = 0; i <= segments; i++)
        {
            float angle = 2f * Mathf.PI * i / segments;
            Vector3 point = new(
                centre.x + Mathf.Cos(angle) * radius,
                centre.y,
                centre.z + Mathf.Sin(angle) * radius);
            if (hasPrevious)
            {
                DrawScreenLine(camera, previous, point, new Color(color.r, color.g, color.b, 0.55f));
            }

            previous = point;
            hasPrevious = true;
        }
    }

    private static void DrawScreenLine(Camera camera, Vector3 fromWorld, Vector3 toWorld, Color color)
    {
        Vector3 fromScreen = camera.WorldToScreenPoint(fromWorld);
        Vector3 toScreen = camera.WorldToScreenPoint(toWorld);
        if (fromScreen.z <= 0f && toScreen.z <= 0f)
        {
            return;
        }

        Vector2 from = CommanderUiScale.ScreenToGui(fromScreen);
        Vector2 to = CommanderUiScale.ScreenToGui(toScreen);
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
        GUI.DrawTexture(new Rect(0f, -2f, length, 4f), CommanderUiTheme.BorderTexture);
        GUI.matrix = saved;
        GUI.color = previousColor;
    }
}
