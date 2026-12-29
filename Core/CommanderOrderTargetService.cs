using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The target-click step of the console orders ATTACK, FIRE POS and MOVE FAST (M11-B, D40/U15): the player presses
/// the order's key (or its card cell), the cursor becomes the order's target - a point, or an area whose radius the
/// wheel sets - and a fresh left click sends it. It follows the same click discipline as building placement and
/// quick reinforce (U16): one press arms, a separate click confirms, RMB or ESC cancels.
/// Client-side only: the order itself travels as a <c>QueueOrder</c> intent and the server resolves and queues it.
/// </summary>
internal sealed class CommanderOrderTargetService
{
    /// <summary>Area radius of a FIRE POS order when it starts, and the step one wheel notch adds.</summary>
    private const float DefaultAreaRadiusMeters = 80f;
    private const float WheelRadiusStepMeters = 10f;
    private const float MinAreaRadiusMeters = 20f;
    private const float MaxAreaRadiusMeters = 400f;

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

    /// <summary>True once the primary button was pressed after the mode began (the unit click that picked the card must not place).</summary>
    internal bool ClickArmed => clickArmed;

    /// <summary>Area radius currently selected for a FIRE POS order, in metres; 0 for the point orders.</summary>
    internal float AreaRadius { get; private set; }

    internal bool HasPoint { get; private set; }

    internal GlobalPosition Point { get; private set; }

    /// <summary>Begins (or switches) the target-click mode for one console order.</summary>
    internal void Begin(CommanderOrderKind kind)
    {
        if (kind == 0)
        {
            return;
        }

        pendingKind = kind;
        clickArmed = false;
        HasPoint = false;
        AreaRadius = kind == CommanderOrderKind.FirePos ? DefaultAreaRadiusMeters : 0f;
    }

    internal void Cancel()
    {
        pendingKind = 0;
        clickArmed = false;
        HasPoint = false;
        AreaRadius = 0f;
    }

    /// <summary>Follows the cursor while a target is being picked: arms the confirm click and sizes a FIRE POS area.</summary>
    internal void Tick()
    {
        if (!IsAwaitingTarget)
        {
            clickArmed = false;
            HasPoint = false;
            return;
        }

        if (CommanderSettings.PrimaryAction.IsDown())
        {
            clickArmed = true;
        }

        if (pendingKind == CommanderOrderKind.FirePos)
        {
            float scroll = Input.mouseScrollDelta.y;
            if (Mathf.Abs(scroll) > 0.01f)
            {
                AreaRadius = Mathf.Clamp(AreaRadius + scroll * WheelRadiusStepMeters, MinAreaRadiusMeters, MaxAreaRadiusMeters);
            }
        }

        HasPoint = CommanderGameAccess.TryRaycastWorldPosition(Input.mousePosition, out GlobalPosition point);
        if (HasPoint)
        {
            Point = point;
        }
    }

    /// <summary>
    /// Left click while awaiting a target: send the order for the current selection. The unit list is read at
    /// confirm time, so the selection frozen by the mode is exactly what gets the order.
    /// </summary>
    internal bool TryConfirmFromScreen(Vector2 screenPosition)
    {
        if (!IsAwaitingTarget || !clickArmed)
        {
            return false;
        }

        if (!CommanderGameAccess.TryRaycastWorldPosition(screenPosition, out GlobalPosition groundPoint))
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
        bool append = CommanderSettings.AddToSelection.IsPressed();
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
            radius);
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
            label = "AIM AT THE GROUND";
        }
        else if (pendingKind == CommanderOrderKind.FirePos)
        {
            label = $"{name}  {AreaRadius:0} m  |  LMB send  RMB cancel  WHEEL size";
        }
        else
        {
            label = $"{name}  |  LMB send  RMB cancel  SHIFT queues";
        }

        Color color = pendingKind switch
        {
            CommanderOrderKind.Attack => new Color(0.95f, 0.45f, 0.25f, 0.95f),
            CommanderOrderKind.FirePos => new Color(0.95f, 0.8f, 0.25f, 0.95f),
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
