using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The build sidebar (U3): factories, fortifications and supply structures in one list. Picking a factory opens the product step;
/// picking an emplacement begins placement immediately. Cost and build time are on every row, taken
/// from <see cref="CommanderFactoryCatalog"/> / <see cref="CommanderConstructionService"/> /
/// <see cref="CommanderProductionRules"/>, so the number shown is the number charged and the time shown is the
/// time it takes to construct.
/// </summary>
internal sealed class CommanderBuildMenu
{
    private const float Pad = 8f;
    private const float RowHeight = 40f;

    private readonly CommanderBuildService buildService;
    private readonly List<VehicleDefinition> products = new();
    private readonly List<ShipDefinition> shipProducts = new();

    private bool open;
    private string selectedFactoryKey = string.Empty;
    private Vector2 scroll;

    internal CommanderBuildMenu(CommanderBuildService buildService)
    {
        this.buildService = buildService;
    }

    internal bool IsOpen => open;

    internal void Toggle()
    {
        if (open)
        {
            Close();
            return;
        }

        open = true;
        selectedFactoryKey = string.Empty;
        scroll = Vector2.zero;
    }

    internal void Close()
    {
        open = false;
        selectedFactoryKey = string.Empty;
        scroll = Vector2.zero;
    }

    internal void Draw()
    {
        if (!open)
        {
            return;
        }

        Rect panel = CommanderHudLayout.BuildMenu;
        CommanderUiTheme.Ensure();
        GUI.Box(panel, string.Empty, CommanderUiTheme.Panel);
        CommanderUiTheme.DrawFrame(panel, 1f);

        float x = panel.x + Pad;
        float width = panel.width - Pad * 2f;
        float y = panel.y + 6f;

        GUI.Label(new Rect(x, y, width - 34f, 22f), selectedFactoryKey.Length == 0 ? "BUILD" : "BUILD: PRODUCT", CommanderUiTheme.Header);
        if (GUI.Button(new Rect(panel.xMax - 34f, y - 2f, 26f, 22f), "X", CommanderUiTheme.DangerButton))
        {
            Close();
            return;
        }

        y += 24f;
        if (selectedFactoryKey.Length > 0)
        {
            string factoryLabel = CommanderFactoryCatalog.GetBuildingLabel(selectedFactoryKey);
            if (GUI.Button(new Rect(x, y, width, 26f), $"< {factoryLabel}", CommanderUiTheme.Button))
            {
                selectedFactoryKey = string.Empty;
                scroll = Vector2.zero;
            }

            y += 30f;
            DrawProducts(panel, y);
            return;
        }

        DrawBuildings(panel, y);
    }

    private void DrawBuildings(Rect panel, float y)
    {
        float x = panel.x + Pad;
        float width = panel.width - Pad * 2f;
        List<string> factories = CommanderFactoryCatalog.GetAvailableFactoryKeys();
        List<string> structures = CommanderFactoryCatalog.GetAvailableStructureKeys();
        List<string> supplies = CommanderFactoryCatalog.GetAvailableSupplyKeys();
        if (factories.Count == 0 && structures.Count == 0 && supplies.Count == 0)
        {
            GUI.Label(new Rect(x, y, width, 40f), "No buildable building exists in this installation.", CommanderUiTheme.MutedLabel);
            return;
        }

        int rowCount = factories.Count + structures.Count + supplies.Count;
        float headerHeight = 22f;
        int headerCount = (factories.Count > 0 ? 1 : 0) + (structures.Count > 0 ? 1 : 0) + (supplies.Count > 0 ? 1 : 0);
        float contentHeight = headerHeight * headerCount + rowCount * (RowHeight + 4f) + 8f;
        Rect view = new(x, y, width, Mathf.Max(40f, panel.yMax - y - Pad));
        Rect inner = new(0f, 0f, view.width - 18f, contentHeight);
        scroll = GUI.BeginScrollView(view, scroll, inner);
        float rowY = 2f;

        if (factories.Count > 0)
        {
            GUI.Label(new Rect(2f, rowY, inner.width - 4f, headerHeight), "FACTORIES", CommanderUiTheme.MutedLabel);
            rowY += headerHeight;
            for (int i = 0; i < factories.Count; i++)
            {
                string key = factories[i];
                float cost = CommanderFactoryCatalog.GetBuildCost(key);
                float seconds = CommanderConstructionService.GetBuildSeconds(cost);
                Rect row = new(2f, rowY, inner.width - 4f, RowHeight);
                if (GUI.Button(
                        row,
                        $"{CommanderFactoryCatalog.GetBuildingLabel(key)}\n{cost:0} cash   {seconds:0}s build",
                        CommanderUiTheme.PrimaryButton))
                {
                    selectedFactoryKey = key;
                    scroll = Vector2.zero;
                    GUI.EndScrollView();
                    return;
                }

                if (row.Contains(Event.current.mousePosition))
                {
                    ShowHint(panel, "One factory makes exactly one product. Pick the building, then the vehicle.");
                }

                rowY += RowHeight + 4f;
            }
        }

        if (structures.Count > 0)
        {
            GUI.Label(new Rect(2f, rowY, inner.width - 4f, headerHeight), "FORTIFICATIONS", CommanderUiTheme.MutedLabel);
            rowY += headerHeight;
            for (int i = 0; i < structures.Count; i++)
            {
                string key = structures[i];
                float cost = CommanderFactoryCatalog.GetBuildCost(key);
                float seconds = CommanderConstructionService.GetBuildSeconds(cost);
                Rect row = new(2f, rowY, inner.width - 4f, RowHeight);
                if (GUI.Button(
                        row,
                        $"{CommanderFactoryCatalog.GetBuildingLabel(key)}\n{cost:0} cash   {seconds:0}s build",
                        CommanderUiTheme.PrimaryButton))
                {
                    buildService.BeginPlacement(key, string.Empty);
                    Close();
                    GUI.EndScrollView();
                    return;
                }

                if (row.Contains(Event.current.mousePosition))
                {
                    ShowHint(panel, "A builder drives there and constructs the fortification. Emplacements arrive armed.");
                }

                rowY += RowHeight + 4f;
            }
        }

        if (supplies.Count > 0)
        {
            GUI.Label(new Rect(2f, rowY, inner.width - 4f, headerHeight), "SUPPLY", CommanderUiTheme.MutedLabel);
            rowY += headerHeight;
            for (int i = 0; i < supplies.Count; i++)
            {
                string key = supplies[i];
                float cost = CommanderFactoryCatalog.GetBuildCost(key);
                float seconds = CommanderConstructionService.GetBuildSeconds(cost);
                Rect row = new(2f, rowY, inner.width - 4f, RowHeight);
                if (GUI.Button(
                        row,
                        $"{CommanderFactoryCatalog.GetBuildingLabel(key)}\n{cost:0} cash   {seconds:0}s build",
                        CommanderUiTheme.PrimaryButton))
                {
                    buildService.BeginPlacement(key, string.Empty);
                    Close();
                    GUI.EndScrollView();
                    return;
                }

                if (row.Contains(Event.current.mousePosition))
                {
                    ShowHint(panel, "A builder drives there and constructs it. Munitions stores arrive fully stocked; a vehicle depot dispenses reserve units.");
                }

                rowY += RowHeight + 4f;
            }
        }

        GUI.EndScrollView();
    }

    private void DrawProducts(Rect panel, float y)
    {
        float x = panel.x + Pad;
        float width = panel.width - Pad * 2f;
        products.Clear();
        products.AddRange(CommanderFactoryCatalog.GetProducts());
        shipProducts.Clear();
        if (CommanderFactoryCatalog.IsShipyardKey(selectedFactoryKey))
        {
            shipProducts.AddRange(CommanderFactoryCatalog.GetShipProducts());
        }

        int totalRows = products.Count + shipProducts.Count;
        if (totalRows == 0)
        {
            GUI.Label(new Rect(x, y, width, 40f), "No vehicle to produce.", CommanderUiTheme.MutedLabel);
            return;
        }

        const string hint = "The factory builds only this product. It pauses when you cannot pay or the reserve is full.";
        string shipHint = "Shipyard (factory_large): produces ships into the naval reserve for launch from our sea spawn point.";
        GUI.Label(new Rect(x, y, width, 30f), hint, CommanderUiTheme.MutedLabel);
        y += 32f;

        float headerHeight = shipProducts.Count > 0 ? 22f : 0f;
        Rect view = new(x, y, width, Mathf.Max(40f, panel.yMax - y - Pad));
        Rect inner = new(0f, 0f, view.width - 18f, totalRows * (RowHeight + 4f) + headerHeight + 8f);
        scroll = GUI.BeginScrollView(view, scroll, inner);
        float rowY = 2f;

        for (int i = 0; i < products.Count; i++)
        {
            VehicleDefinition product = products[i];
            float cost = CommanderProductionRules.GetCost(product);
            float seconds = CommanderProductionRules.GetSeconds(product);
            Rect row = new(2f, rowY, inner.width - 4f, RowHeight);
            if (GUI.Button(row, $"{CommanderGameAccess.GetVehicleLabel(product)}\n{cost:0} cash   {seconds:0}s", CommanderUiTheme.PrimaryButton))
            {
                buildService.BeginPlacement(selectedFactoryKey, CommanderGameAccess.GetDefinitionKey(product));
                Close();
                GUI.EndScrollView();
                return;
            }

            if (row.Contains(Event.current.mousePosition))
            {
                ShowHint(panel, hint);
            }

            rowY += RowHeight + 4f;
        }

        if (shipProducts.Count > 0)
        {
            GUI.Label(new Rect(2f, rowY + 2f, inner.width - 4f, headerHeight), "SHIPS (NAVAL RESERVE)", CommanderUiTheme.MutedLabel);
            rowY += headerHeight;
            for (int i = 0; i < shipProducts.Count; i++)
            {
                ShipDefinition ship = shipProducts[i];
                float cost = CommanderProductionRules.GetCost(ship);
                float seconds = CommanderProductionRules.GetSeconds(ship);
                Rect row = new(2f, rowY, inner.width - 4f, RowHeight);
                if (GUI.Button(row, $"{CommanderGameAccess.GetUnitDefinitionLabel(ship)}\n{cost:0} cash   {seconds:0}s", CommanderUiTheme.PrimaryButton))
                {
                    buildService.BeginPlacement(selectedFactoryKey, CommanderGameAccess.GetDefinitionKey(ship));
                    Close();
                    GUI.EndScrollView();
                    return;
                }

                if (row.Contains(Event.current.mousePosition))
                {
                    ShowHint(panel, shipHint);
                }

                rowY += RowHeight + 4f;
            }
        }

        GUI.EndScrollView();
    }

    private static void ShowHint(Rect panel, string hint)
    {
        Rect tip = new(panel.x, panel.yMax + 4f, panel.width, 34f);
        GUI.Box(tip, string.Empty, CommanderUiTheme.Panel);
        GUI.Label(new Rect(tip.x + 6f, tip.y + 2f, tip.width - 12f, 30f), hint, CommanderUiTheme.MutedLabel);
    }

    /// <summary>
    /// The placement ghost while the player is positioning a building (U3): a marker at the cursor, tinted green when
    /// the spot is legal and red when it is not, with the reason in the label. Drawn in HUD space.
    /// </summary>
    internal void DrawPlacementGhost()
    {
        if (!buildService.IsPlacing)
        {
            return;
        }

        Camera? camera = SceneSingleton<CameraStateManager>.i?.mainCamera;
        if (camera == null)
        {
            return;
        }

        string buildingLabel = CommanderFactoryCatalog.GetBuildingLabel(buildService.BuildingKey);
        bool isFactory = CommanderFactoryCatalog.IsFactoryKey(buildService.BuildingKey);
        string productLabel = CommanderGameAccess.TryResolveProducibleDefinition(buildService.ProductKey, out UnitDefinition definition)
            ? CommanderGameAccess.GetUnitDefinitionLabel(definition)
            : buildService.ProductKey;
        float buildSeconds = CommanderConstructionService.GetBuildSeconds(
            CommanderFactoryCatalog.GetBuildCost(buildService.BuildingKey));

        string label;
        Color color;
        if (!buildService.HasPoint)
        {
            label = "AIM AT GROUND";
            color = new Color(0.9f, 0.4f, 0.35f, 0.95f);
        }
        else if (!buildService.IsValid)
        {
            label = buildService.Error.ToUpperInvariant();
            color = new Color(0.9f, 0.4f, 0.35f, 0.95f);
        }
        else
        {
            string target = isFactory && productLabel.Length > 0
                ? $"{buildingLabel.ToUpperInvariant()}  |  {productLabel.ToUpperInvariant()}"
                : buildingLabel.ToUpperInvariant();
            label = $"PLACE {target}  |  {buildSeconds:0}s   LMB place  RMB cancel  WHEEL rotate";
            color = new Color(0.4f, 0.9f, 0.55f, 0.95f);
        }

        if (buildService.HasPoint)
        {
            DrawFootprint(camera, buildService.Point.ToLocalPosition(), buildService.Yaw, color, CommanderBuildService.Instance?.BuildingKey);
        }

        // The label sits above the footprint (or at the cursor while there is no ground point yet), small so it does
        // not hide the thing it describes.
        Vector2 labelPoint;
        if (buildService.HasPoint)
        {
            Vector3 screen = camera.WorldToScreenPoint(buildService.Point.ToLocalPosition());
            labelPoint = screen.z > 0f ? CommanderUiScale.ScreenToGui(screen) : CommanderUiScale.ScreenToGui(Input.mousePosition);
            labelPoint.y -= 70f;
        }
        else
        {
            labelPoint = CommanderUiScale.ScreenToGui(Input.mousePosition);
        }

        GUIStyle style = CommanderUiTheme.MutedLabel;
        float width = Mathf.Max(150f, style.CalcSize(new GUIContent(label)).x + 14f);
        Rect marker = new(labelPoint.x - width * 0.5f, labelPoint.y - 12f, width, 24f);
        Color previous = GUI.color;
        GUI.color = color;
        GUI.Box(marker, string.Empty, CommanderUiTheme.Panel);
        CommanderUiTheme.DrawFrame(marker, 1f);
        GUI.color = previous;
        GUI.Label(marker, label, CommanderUiTheme.MutedLabel);
    }

    /// <summary>
    /// The footprint of the factory about to be built: its own width and length, rotated by the placement yaw and
    /// projected onto the screen, outlined plus a cross at the centre. This is the actual ghost - the text hint is
    /// only its label.
    /// </summary>
    /// <summary>
    /// Footprint outlines for the build orders whose builder is still on the way, so the player can see where the
    /// factory will go while the CEV drives there. Amber, with the building name.
    /// </summary>
    internal void DrawPendingOrders()
    {
        if (CommanderBuildOrderService.PendingCount == 0)
        {
            return;
        }

        Camera? camera = SceneSingleton<CameraStateManager>.i?.mainCamera;
        if (camera == null)
        {
            return;
        }

        CommanderBuildOrderService.CopyPending(pendingViews);
        for (int i = 0; i < pendingViews.Count; i++)
        {
            CommanderBuildOrderService.PendingView order = pendingViews[i];
            string label = CommanderFactoryCatalog.GetBuildingLabel(order.BuildingKey).ToUpperInvariant();
            string phase = order.Progress >= 0f ? $"BUILDING {order.Progress:P0}  " : "PLANNED  ";
            Vector3 ground = order.Position.ToLocalPosition();
            Color color = order.IsSelected
                ? new Color(0.35f, 0.9f, 1f, 0.95f)
                : new Color(0.95f, 0.75f, 0.25f, 0.9f);
            DrawFootprint(camera, ground, order.Yaw, color, order.BuildingKey);

            Vector3 screen = camera.WorldToScreenPoint(ground + Vector3.up * 2f);
            if (screen.z <= 0f)
            {
                continue;
            }

            Vector2 guiPoint = CommanderUiScale.ScreenToGui(screen);
            Rect marker = new(guiPoint.x - 110f, guiPoint.y - 56f, 220f, 22f);
            GUI.Box(marker, string.Empty, CommanderUiTheme.Panel);
            string prefix = order.IsSelected ? $"SELECTED  {phase}" : phase;
            GUI.Label(marker, $"{prefix}{label}", CommanderUiTheme.MutedLabel);
        }
    }

    private readonly List<CommanderBuildOrderService.PendingView> pendingViews = new();

    private static void DrawFootprint(Camera camera, Vector3 groundCentre, float yaw, Color color, string? buildingKey)
    {
        CommanderConstructionService.GetFootprint(buildingKey, out float length, out float width);
        Quaternion rotation = Quaternion.Euler(0f, yaw, 0f);
        Vector3 halfRight = rotation * Vector3.right * (width * 0.5f);
        Vector3 halfForward = rotation * Vector3.forward * (length * 0.5f);
        Vector3 centre = groundCentre + Vector3.up * 1.5f;

        Vector2[] corners =
        {
            ToGui(camera, centre - halfRight - halfForward),
            ToGui(camera, centre + halfRight - halfForward),
            ToGui(camera, centre + halfRight + halfForward),
            ToGui(camera, centre - halfRight + halfForward),
        };

        Color previous = GUI.color;
        GUI.color = color;
        for (int i = 0; i < corners.Length; i++)
        {
            Vector2 a = corners[i];
            Vector2 b = corners[(i + 1) % corners.Length];
            if (float.IsNaN(a.x) || float.IsNaN(b.x))
            {
                continue;
            }

            DrawGuiLine(a, b, 2.5f);
        }

        Vector2 middle = ToGui(camera, centre);
        if (!float.IsNaN(middle.x))
        {
            DrawGuiLine(middle - new Vector2(12f, 0f), middle + new Vector2(12f, 0f), 2f);
            DrawGuiLine(middle - new Vector2(0f, 12f), middle + new Vector2(0f, 12f), 2f);
            DrawGuiLine(corners[0], corners[2], 1f);
            DrawGuiLine(corners[1], corners[3], 1f);
        }

        // The front of the building (M11-P, O22): an arrow out through the front edge with a FRONT tag, so a
        // building with an exit - a vehicle depot's spawn rail - can be turned to face where units should come out.
        DrawFrontMarker(camera, groundCentre, yaw, color, buildingKey);

        GUI.color = previous;
    }

    /// <summary>
    /// The FRONT indicator on a footprint (M11-P, O22, owner: "Add a 'front' indicator for the building to aid the
    /// player in placing things with exits like the vehicle depot"): an arrow from the centre out to the front
    /// (or the prefab's own exit) with a FRONT / FRONT EXIT tag at the tip. Drawn with the same colour as the
    /// footprint so an illegal spot reads red here too.
    /// </summary>
    private static void DrawFrontMarker(Camera camera, Vector3 groundCentre, float yaw, Color color, string? buildingKey)
    {
        CommanderConstructionService.GetFrontMarker(groundCentre, yaw, buildingKey, out Vector3 frontPoint, out bool isExit);
        Vector3 lift = Vector3.up * 1.5f;
        Vector2 from = ToGui(camera, groundCentre + lift);
        Vector2 tip = ToGui(camera, frontPoint + lift);
        if (float.IsNaN(from.x) || float.IsNaN(tip.x))
        {
            return;
        }

        Vector2 delta = tip - from;
        if (delta.sqrMagnitude < 1f)
        {
            return;
        }

        Vector2 direction = delta.normalized;
        Vector2 perpendicular = new(-direction.y, direction.x);
        Color previous = GUI.color;
        GUI.color = color;
        DrawGuiLine(from, tip, 3f);
        DrawGuiLine(tip, tip - direction * 14f + perpendicular * 8f, 3f);
        DrawGuiLine(tip, tip - direction * 14f - perpendicular * 8f, 3f);
        GUI.color = previous;

        string tag = isExit ? "FRONT  EXIT" : "FRONT";
        GUIStyle style = CommanderUiTheme.MutedLabel;
        Vector2 size = style.CalcSize(new GUIContent(tag));
        Vector2 anchor = tip + direction * (size.x * 0.5f + 12f);
        Rect label = new(anchor.x - size.x * 0.5f - 5f, anchor.y - size.y * 0.5f, size.x + 10f, size.y);
        GUI.Box(label, string.Empty, CommanderUiTheme.Panel);
        GUI.Label(label, tag, style);
    }

    private static Vector2 ToGui(Camera camera, Vector3 world)
    {
        Vector3 screen = camera.WorldToScreenPoint(world);
        return screen.z <= 0f ? new Vector2(float.NaN, float.NaN) : CommanderUiScale.ScreenToGui(screen);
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
        if (length < 0.5f)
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

        GUI.matrix = rotated;
        GUI.DrawTexture(new Rect(0f, -thickness * 0.5f, length, thickness), CommanderUiTheme.BorderTexture);
        GUI.matrix = saved;
    }

}
