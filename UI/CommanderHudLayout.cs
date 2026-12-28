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
/// </summary>
internal static class CommanderHudLayout
{
    internal const float TopBarHeight = 34f;
    internal const float Margin = 12f;
    internal const float SelectionCardWidth = 420f;
    internal const float SelectionCardHeight = 96f;
    internal const float CommandCardWidth = 300f;
    internal const float CommandCardHeight = 150f;
    internal const float GroupCardHeight = 34f;
    internal const float BuildMenuWidth = 300f;

    internal static Rect TopBar => new(0f, 0f, CommanderUiScale.Width, TopBarHeight);

    internal static Rect CommandCard => new(
        CommanderUiScale.Width - CommandCardWidth - Margin,
        CommanderUiScale.Height - CommandCardHeight - Margin,
        CommandCardWidth,
        CommandCardHeight);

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
