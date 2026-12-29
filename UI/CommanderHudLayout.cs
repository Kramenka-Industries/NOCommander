using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The one place that computes every Commander HUD rectangle (U1): a fixed edge layout in the scaled GUI space of
/// <see cref="CommanderUiScale"/>, so panels never drift and muscle memory works. Top bar across the top, selection
/// card bottom-left, command card bottom-right with the control-group strip above it; the battlefield centre stays
/// clear. The map lives in the fixed tactical-map window at the top right
/// (<see cref="CommanderTacticalMapService"/>), not in the HUD.
/// Everything here is recomputed each frame from the current screen size, so a resolution change needs no reset.
///
/// Two panels are conditional (owner feedback after UI-2): the command card only exists while something is
/// selected, and the group strip only while at least one control group has units. When the command card is hidden
/// the group strip drops to the bottom edge in its place.
///
/// The command card is 3 wide by 4 tall (M11-G, O2): the 3x3 unit/order grid on top and one contextual row of three
/// slots below it (BUILD, RADAR ON/OFF, the merged DISBAND/DEL cell).
/// </summary>
internal static class CommanderHudLayout
{
    internal const float TopBarHeight = 34f;
    internal const float Margin = 12f;
    internal const float SelectionCardWidth = 420f;
    internal const float SelectionCardHeight = 118f;
    internal const float CommandCardWidth = 300f;

    /// <summary>The 3x3 unit/order grid, which keeps its size; the contextual row is added below it.</summary>
    internal const float CommandCardGridHeight = 150f;

    /// <summary>Height of the fourth, contextual row (one cell row plus the gap above it).</summary>
    internal const float CommandCardContextRowHeight = 44f;
    internal const float CommandCardRowGap = 4f;
    internal const float CommandCardHeight = CommandCardGridHeight + CommandCardRowGap + CommandCardContextRowHeight;
    internal const float GroupCardHeight = 34f;
    internal const float BuildMenuWidth = 300f;

    internal static Rect TopBar => new(0f, 0f, CommanderUiScale.Width, TopBarHeight);

    internal static Rect CommandCard => new(
        CommanderUiScale.Width - CommandCardWidth - Margin,
        CommanderUiScale.Height - CommandCardHeight - Margin,
        CommandCardWidth,
        CommandCardHeight);

    /// <summary>The 3x3 unit/order grid: the top part of the command card.</summary>
    internal static Rect CommandCardGrid => new(CommandCard.x, CommandCard.y, CommandCard.width, CommandCardGridHeight);

    /// <summary>The contextual row under the grid: BUILD, RADAR ON/OFF and the merged DISBAND/DEL cell.</summary>
    internal static Rect CommandCardContextRow => new(
        CommandCard.x,
        CommandCard.y + CommandCardGridHeight + CommandCardRowGap,
        CommandCard.width,
        CommandCardContextRowHeight);

    /// <summary>The control-group strip: above the command card while it is shown, else bottom-right.</summary>
    internal static Rect GroupCard(bool commandCardVisible)
    {
        float y = commandCardVisible
            ? CommandCard.y - GroupCardHeight - 6f
            : CommanderUiScale.Height - GroupCardHeight - Margin;
        return new Rect(CommandCard.x, y, CommandCard.width, GroupCardHeight);
    }

    /// <summary>
    /// The build sidebar (U3): left-hand column between the top bar and the selection card, open only while the
    /// player is choosing a factory and its product. Left side because the tactical map owns the right-hand corner.
    /// </summary>
    internal static Rect BuildMenu
    {
        get
        {
            float top = TopBarHeight + Margin;
            float bottom = CommanderUiScale.Height - SelectionCardHeight - Margin * 2f;
            float height = Mathf.Max(160f, bottom - top);
            return new Rect(Margin, top, BuildMenuWidth, height);
        }
    }

    /// <summary>The selection card is bottom-left, clear of the command card, the group strip and the build menu.</summary>
    internal static Rect SelectionCard
    {
        get
        {
            float width = Mathf.Min(SelectionCardWidth, Mathf.Max(160f, GroupCard(true).x - Margin * 2f));
            return new Rect(Margin, CommanderUiScale.Height - SelectionCardHeight - Margin, width, SelectionCardHeight);
        }
    }

    /// <summary>
    /// True when a screen point (in pixels, Y=0 at the bottom) is over any docked HUD panel that is currently shown.
    /// </summary>
    internal static bool ContainsScreenPoint(Vector2 screenPoint, bool selectionVisible, bool groupVisible, bool buildMenuVisible)
    {
        Vector2 gui = CommanderUiScale.ScreenToGui(screenPoint);
        return TopBar.Contains(gui)
            || (selectionVisible && SelectionCard.Contains(gui))
            || (buildMenuVisible && BuildMenu.Contains(gui))
            || (groupVisible && GroupCard(selectionVisible).Contains(gui))
            || (selectionVisible && CommandCard.Contains(gui));
    }
}
