using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The build flow's placement step (U3): the player picked a factory + product, a fortification or a supply structure in the build
/// menu, and now moves a ghost over the ground. The ghost position comes from the cursor, the mouse wheel turns it,
/// left click confirms (which sends the same <c>BuildFactory</c> intent the debug key used) and right click cancels.
/// All placement legality is the construction service's own check, so the tint is exactly what the order will
/// accept. Client-side state only: the server still validates and charges.
/// </summary>
internal sealed class CommanderBuildService
{
    private const float WheelDegrees = 15f;

    internal static CommanderBuildService? Instance { get; private set; }

    private string buildingKey = string.Empty;
    private string productKey = string.Empty;

    /// <summary>
    /// True once the primary button has been pressed down *after* placement began. The click that picks the product
    /// in the build menu ends with a mouse-up that would otherwise also read as the placement click (owner: the
    /// product choice placed the factory), so a fresh press is required before <see cref="Confirm"/> will act.
    /// </summary>
    private bool clickArmed;

    /// <summary>How often the world obstruction scan re-runs; the ghost raycast itself still follows the cursor.</summary>
    private const float ValidationIntervalSeconds = 0.15f;

    private GlobalPosition lastValidatedPoint;
    private float nextValidationAt;

    internal CommanderBuildService()
    {
        Instance = this;
    }

    /// <summary>True while the player is placing a building ghost (a product is only needed for factories).</summary>
    internal bool IsPlacing => buildingKey.Length > 0;

    internal string BuildingKey => buildingKey;

    internal string ProductKey => productKey;

    internal float Yaw { get; private set; }

    internal bool HasPoint { get; private set; }

    internal bool IsValid { get; private set; }

    internal GlobalPosition Point { get; private set; }

    internal string Error { get; private set; } = string.Empty;

    /// <summary>Arms placement for a buildable chosen in the build menu; a factory also carries its product.</summary>
    internal void BeginPlacement(string chosenBuildingKey, string chosenProductKey)
    {
        buildingKey = chosenBuildingKey ?? string.Empty;
        productKey = chosenProductKey ?? string.Empty;
        Yaw = CameraYaw();
        HasPoint = false;
        IsValid = false;
        Error = string.Empty;
        clickArmed = false;
        nextValidationAt = 0f;
    }

    internal void Cancel()
    {
        buildingKey = string.Empty;
        productKey = string.Empty;
        HasPoint = false;
        IsValid = false;
        Error = string.Empty;
        clickArmed = false;
    }

    /// <summary>Follows the cursor and the mouse wheel while placing.</summary>
    internal void Tick()
    {
        if (!IsPlacing)
        {
            return;
        }

        // Debounce: only a press that happens while placing arms the confirm click.
        if (CommanderShortcutInput.IsDown(CommanderSettings.PrimaryAction))
        {
            clickArmed = true;
        }

        float scroll = Input.mouseScrollDelta.y;
        if (Mathf.Abs(scroll) > 0.01f)
        {
            Yaw = Mathf.Repeat(Yaw + scroll * WheelDegrees, 360f);
        }

        Vector2 cursor = Input.mousePosition;
        HasPoint = CommanderConstructionService.TryFindPlacementPoint(cursor, out GlobalPosition point, out string findError);
        if (!HasPoint)
        {
            IsValid = false;
            Error = findError;
            return;
        }

        Point = point;

        // The obstruction scan walks every building and unit in the scene, so it runs at most every 0.15 s (or at
        // once when the cursor jumps to a clearly different spot) - re-running it every frame was the slowdown.
        bool due = Time.unscaledTime >= nextValidationAt;
        bool jumped = CommanderGameAccess.HorizontalDistance(lastValidatedPoint.ToLocalPosition(), point.ToLocalPosition()) > 8f;
        if (!due && !jumped)
        {
            return;
        }

        lastValidatedPoint = point;
        nextValidationAt = Time.unscaledTime + ValidationIntervalSeconds;
        IsValid = CommanderConstructionService.TryValidatePlacementFor(buildingKey, point, out string error);
        Error = error;
    }

    /// <summary>
    /// Left click: pay for and order the building at the ghost, then leave placement mode. Ignored until the player
    /// has pressed the button down again after placement began (see <see cref="clickArmed"/>).
    /// </summary>
    internal void Confirm()
    {
        if (!IsPlacing || !clickArmed)
        {
            return;
        }

        if (!HasPoint)
        {
            CommanderProductionService.SetStatus(Error);
            return;
        }

        if (!IsValid)
        {
            CommanderProductionService.SetStatus(Error);
            return;
        }

        string placingKey = buildingKey;
        string placingProduct = productKey;
        GlobalPosition position = Point;
        float yaw = Yaw;
        clickArmed = false;
        Cancel();
        CommanderStateService.RequestBuildFactory(placingKey, placingProduct, position, yaw);
    }

    private static float CameraYaw()
    {
        Camera? viewCamera = SceneSingleton<CameraStateManager>.i?.mainCamera;
        return viewCamera != null ? viewCamera.transform.eulerAngles.y : 0f;
    }
}
