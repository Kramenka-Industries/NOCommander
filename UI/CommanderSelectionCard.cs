using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The selection readout (U6, U1): identity, hold state, health, ammo and the current order for one unit - the order
/// line naming its kind and the transport mode that kind implies (M11-F) - or a per-type count summary with combined
/// health for a multi-selection. No portraits - the mod has no unit art and an empty frame is worse than none.
/// Read-only; the orders live on the command card next to it.
/// </summary>
internal sealed class CommanderSelectionCard
{
    private const float Padding = 8f;
    private const float BarHeight = 10f;

    private readonly CommanderSelectionService selectionService;
    private readonly StringBuilder builder = new();
    private readonly Dictionary<string, int> typeCounts = new();

    internal CommanderSelectionCard(CommanderSelectionService selectionService)
    {
        this.selectionService = selectionService;
    }

    internal void Draw()
    {
        Rect card = CommanderHudLayout.SelectionCard;
        CommanderUiTheme.Ensure();
        GUI.Box(card, string.Empty, CommanderUiTheme.Panel);

        if (selectionService.HasPendingOrder)
        {
            CommanderState? state = CommanderStateService.LocalState;
            if (state != null)
            {
                for (int i = 0; i < state.PendingBuilds.Count; i++)
                {
                    CommanderPendingBuildEntry entry = state.PendingBuilds[i];
                    if (entry.OrderId == selectionService.SelectedPendingOrderId)
                    {
                        DrawPendingOrder(card, entry);
                        return;
                    }
                }
            }
        }

        IReadOnlyList<Unit> selected = selectionService.SelectedUnits;
        if (selected.Count == 0)
        {
            GUI.Label(new Rect(card.x + Padding, card.y + 8f, card.width - Padding * 2f, 20f), "NO SELECTION", CommanderUiTheme.MutedLabel);
            GUI.Label(
                new Rect(card.x + Padding, card.y + 32f, card.width - Padding * 2f, 40f),
                "Right-drag a box over friendly units, or click the minimap to look around.",
                CommanderUiTheme.MutedLabel);
            return;
        }

        Unit? focused = selectionService.FocusedSelection;
        if (selected.Count == 1 && focused != null)
        {
            DrawSingle(card, focused);
        }
        else
        {
            DrawGroup(card, selected, focused);
        }
    }

    /// <summary>The planned-build readout for a selected pending order (UI-3): what will rise, what it costs, who builds.</summary>
    private void DrawPendingOrder(Rect card, CommanderPendingBuildEntry entry)
    {
        float x = card.x + Padding;
        float width = card.width - Padding * 2f;
        float y = card.y + 6f;

        string buildingLabel = CommanderFactoryCatalog.GetBuildingLabel(entry.BuildingKey);
        bool constructing = entry.Progress >= 0f;
        GUI.Label(
            new Rect(x, y, width, 22f),
            $"{(constructing ? "BUILDING" : "PLANNED")}  {buildingLabel}",
            CommanderUiTheme.Header);
        y += 24f;

        bool isFactory = CommanderFactoryCatalog.IsFactoryKey(entry.BuildingKey);
        string productLabel = CommanderGameAccess.TryResolveProducibleDefinition(entry.ProductKey, out UnitDefinition definition)
            ? CommanderGameAccess.GetUnitDefinitionLabel(definition)
            : entry.ProductKey;
        string kindLabel = isFactory
            ? $"Product: {productLabel}"
            : CommanderFactoryCatalog.IsSupplyKey(entry.BuildingKey) ? "Supply structure" : "Fortification";
        GUI.Label(new Rect(x, y, width, 20f), kindLabel, CommanderUiTheme.Label);
        y += 20f;

        string builderLabel = constructing ? "under construction" : "builder en route";
        if (entry.BuilderId != 0u && new PersistentID { Id = entry.BuilderId }.TryGetUnit(out Unit builder) && builder != null)
        {
            builderLabel = constructing
                ? $"{CommanderGameAccess.GetUnitLabel(builder)} building {entry.Progress:P0}"
                : $"{CommanderGameAccess.GetUnitLabel(builder)} en route";
        }

        GUI.Label(new Rect(x, y, width, 20f), $"{entry.Cost:0} cash paid  |  {builderLabel}", CommanderUiTheme.MutedLabel);
        y += 20f;
        GUI.Label(
            new Rect(x, y, width, 20f),
            "CANCEL refunds the full cost; BUILD HERE sends the selected or closest CEV.",
            CommanderUiTheme.MutedLabel);
    }

    private void DrawSingle(Rect card, Unit unit)
    {
        float x = card.x + Padding;
        float width = card.width - Padding * 2f;
        float y = card.y + 6f;

        GUI.Label(new Rect(x, y, width - 120f, 22f), CommanderGameAccess.GetUnitLabel(unit), CommanderUiTheme.Header);
        bool hold = IsHolding(unit);
        if (hold)
        {
            GUI.Label(new Rect(card.xMax - 100f, y, 92f, 22f), "HOLD", CommanderUiTheme.Header);
        }

        y += 24f;
        float health = HealthFraction(unit);
        DrawBar(new Rect(x, y, width * 0.5f - 6f, BarHeight), health, $"HP {health * 100f:0}%");
        float ammo = AmmoFraction(unit);
        DrawBar(new Rect(x + width * 0.5f + 6f, y, width * 0.5f - 6f, BarHeight), ammo, $"AMMO {ammo * 100f:0}%");

        y += BarHeight + 8f;
        builder.Clear();
        builder.Append(CommanderGameAccess.GetVehicleCategoryLabel(unit.definition as VehicleDefinition));
        if (unit is Ship)
        {
            builder.Append("  |  ship");
        }

        GUI.Label(new Rect(x, y, width, 20f), builder.ToString(), CommanderUiTheme.MutedLabel);

        y += 20f;
        if (CommanderStateService.LocalState != null
            && CommanderStateService.LocalState.TryGetCarryForHauler(unit.persistentID.Id, out CommanderCarryEntry carry))
        {
            GUI.Label(new Rect(x, y, width, 20f), DescribeCarry(carry), CommanderUiTheme.Label);
            y += 20f;
        }

        builder.Clear();
        // Queued orders (M11-A, M11-B): the head is the order the unit is executing and names its kind, the rest
        // wait their turn. The transport mode is part of that order (O1, M11-F) - MOVE FAST travels by road, every
        // other ground order drives across country - so it is read off the synced head kind instead of a unit
        // setting, which no longer exists.
        int queued = CommanderOrderQueueService.QueuedCount(unit.persistentID.Id);
        byte headKind = CommanderOrderQueueService.HeadOrderKind(unit.persistentID.Id);
        if (queued > 0)
        {
            builder.Append("ORDER  ").Append(CommanderOrderQueueService.OrderKindLabel(headKind));
            if (unit is GroundVehicle)
            {
                builder.Append("  |  ").Append(TransportModeLabel(headKind));
            }
        }
        else if (CommanderGameAccess.TryGetCurrentCommandPosition(unit, out _))
        {
            builder.Append("ORDER  moving");
        }
        else
        {
            builder.Append("ORDER  idle");
        }

        if (queued > 0)
        {
            builder.Append("  |  ORDERS ").Append(queued);
        }

        if (CommanderOwnershipService.TryGetOwner(unit.persistentID.Id, out _))
        {
            builder.Append("  |  commander unit");
        }

        GUI.Label(new Rect(x, y, width, 20f), builder.ToString(), CommanderUiTheme.MutedLabel);
    }

    private void DrawGroup(Rect card, IReadOnlyList<Unit> selected, Unit? focused)
    {
        float x = card.x + Padding;
        float width = card.width - Padding * 2f;
        float y = card.y + 6f;

        GUI.Label(new Rect(x, y, width, 22f), $"{selected.Count} UNITS SELECTED", CommanderUiTheme.Header);
        if (focused != null)
        {
            GUI.Label(new Rect(card.xMax - 150f, y, 142f, 22f), CommanderGameAccess.GetUnitLabel(focused), CommanderUiTheme.MutedLabel);
        }

        y += 24f;
        typeCounts.Clear();
        float health = 0f;
        for (int i = 0; i < selected.Count; i++)
        {
            Unit unit = selected[i];
            string key = CommanderGameAccess.GetVehicleCategoryLabel(unit.definition as VehicleDefinition);
            typeCounts.TryGetValue(key, out int count);
            typeCounts[key] = count + 1;
            health += HealthFraction(unit);
        }

        DrawBar(new Rect(x, y, width, BarHeight), health / selected.Count, $"HP {health / selected.Count * 100f:0}%");
        y += BarHeight + 8f;

        builder.Clear();
        foreach (KeyValuePair<string, int> pair in typeCounts)
        {
            if (builder.Length > 0)
            {
                builder.Append("   ");
            }

            builder.Append(pair.Value).Append("x ").Append(pair.Key);
        }

        GUI.Label(new Rect(x, y, width, 20f), builder.ToString(), CommanderUiTheme.Label);
        y += 20f;

        // Total queued orders across the selection (M11-A).
        int queuedTotal = 0;
        int withQueue = 0;
        for (int i = 0; i < selected.Count; i++)
        {
            int count = CommanderOrderQueueService.QueuedCount(selected[i].persistentID.Id);
            queuedTotal += count;
            if (count > 0)
            {
                withQueue++;
            }
        }

        if (queuedTotal > 0)
        {
            GUI.Label(
                new Rect(x, y, width, 20f),
                $"ORDERS {queuedTotal}  |  {withQueue} of {selected.Count} units have a plan",
                CommanderUiTheme.Label);
            y += 20f;
        }

        GUI.Label(
            new Rect(x, y, width, 20f),
            "Orders in the command card apply to every selected unit that can take them.",
            CommanderUiTheme.MutedLabel);
    }

    private static void DrawBar(Rect rect, float fraction, string label)
    {
        GUI.Box(rect, string.Empty, CommanderUiTheme.Panel);
        Color previous = GUI.color;
        GUI.color = fraction >= 0.6f ? new Color(0.35f, 0.8f, 0.45f, 0.95f)
            : fraction >= 0.3f ? new Color(0.9f, 0.75f, 0.25f, 0.95f)
            : new Color(0.85f, 0.3f, 0.25f, 0.95f);
        GUI.DrawTexture(new Rect(rect.x + 1f, rect.y + 1f, (rect.width - 2f) * Mathf.Clamp01(fraction), rect.height - 2f), CommanderUiTheme.BorderTexture);
        GUI.color = previous;
        CommanderUiTheme.DrawFrame(rect, 1f);
        GUI.Label(new Rect(rect.x + 4f, rect.y - 2f, rect.width - 8f, rect.height + 4f), label, CommanderUiTheme.MutedLabel);
    }

    /// <summary>
    /// Unit parts start at 100 hit points and damage only ever subtracts, so the average of the clamped part values
    /// is a usable health percentage without needing a max the game does not expose.
    /// </summary>
    internal static float HealthFraction(Unit? unit)
    {
        List<UnitPart>? parts = unit != null ? unit.GetAllParts() : null;
        if (parts == null || parts.Count == 0)
        {
            return unit != null && !unit.disabled ? 1f : 0f;
        }

        float total = 0f;
        int counted = 0;
        for (int i = 0; i < parts.Count; i++)
        {
            UnitPart part = parts[i];
            if (part == null)
            {
                continue;
            }

            total += Mathf.Clamp01(part.hitPoints / 100f);
            counted++;
        }

        return counted > 0 ? total / counted : 1f;
    }

    internal static float AmmoFraction(Unit? unit)
    {
        return unit != null ? Mathf.Clamp01(unit.GetAmmoLevel()) : 0f;
    }

    /// <summary>The transport indicator line for a hauler that is loading, carrying, towing or unloading a payload (M17, O51).</summary>
    private static string DescribeCarry(CommanderCarryEntry carry)
    {
        string name = string.IsNullOrEmpty(carry.PayloadName) ? "payload" : carry.PayloadName;
        return carry.Stage switch
        {
            (byte)CommanderCarryStage.Approaching => $"TRANSPORT  driving to load {name}",
            (byte)CommanderCarryStage.Loading => $"TRANSPORT  LOADING {name}  {Mathf.Clamp01(carry.Progress):P0}",
            (byte)CommanderCarryStage.Unloading => $"TRANSPORT  UNLOADING {name}  {Mathf.Clamp01(carry.Progress):P0}",
            _ => carry.Mode == (byte)CommanderCarryMode.Container
                ? $"TRANSPORT  CARRYING {name}"
                : $"TRANSPORT  TOWING {name}",
        };
    }

    /// <summary>Hold state is readable for ground vehicles only: the ship's hold flag has no accessor.</summary>
    private static bool IsHolding(Unit unit)
    {
        return unit is GroundVehicle vehicle && vehicle.NetworkholdPosition;
    }

    /// <summary>How the head order travels (O1, M11-F): MOVE FAST and FAST ATTACK take the road network, everything else crosses country.</summary>
    private static string TransportModeLabel(byte headKind)
    {
        return headKind == (byte)CommanderOrderKind.MoveFast || headKind == (byte)CommanderOrderKind.FastAttack
            ? "roads"
            : "cross-country";
    }
}
