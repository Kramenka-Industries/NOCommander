using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The control-group strip (Ctrl+1-9 assigns, 1-9 recalls): nine slots above the command card showing how many
/// units each group holds, with the live count refreshed as units die. Clicking a slot recalls the group, which is
/// the mouse way to do what the number keys do - the group card is what replaced the pinned-unit list.
/// </summary>
internal sealed class CommanderGroupCard
{
    private const float Pad = 3f;

    private readonly CommanderSelectionService selectionService;

    internal CommanderGroupCard(CommanderSelectionService selectionService)
    {
        this.selectionService = selectionService;
    }

    /// <summary>True when at least one control group still holds a living unit; the strip hides otherwise.</summary>
    internal bool HasAnyActiveGroup
    {
        get
        {
            for (int i = 0; i < selectionService.ControlGroupCount; i++)
            {
                if (selectionService.GetControlGroupCount(i) > 0)
                {
                    return true;
                }
            }

            return false;
        }
    }

    internal void Draw(bool commandCardVisible)
    {
        Rect strip = CommanderHudLayout.GroupCard(commandCardVisible);
        CommanderUiTheme.Ensure();
        GUI.Box(strip, string.Empty, CommanderUiTheme.Panel);

        int groups = selectionService.ControlGroupCount;
        float slotWidth = (strip.width - Pad * 2f - 2f * (groups - 1)) / Mathf.Max(1, groups);
        bool oldEnabled = GUI.enabled;

        for (int i = 0; i < groups; i++)
        {
            int count = selectionService.GetControlGroupCount(i);
            Rect slot = new(strip.x + Pad + i * (slotWidth + 2f), strip.y + Pad, slotWidth, strip.height - Pad * 2f);
            GUI.enabled = oldEnabled && count > 0;
            GUIStyle style = count > 0 ? CommanderUiTheme.PrimaryButton : CommanderUiTheme.Button;
            if (GUI.Button(slot, $"{i + 1}\n{count}", style) && count > 0)
            {
                selectionService.RecallControlGroup(i);
            }

            GUI.enabled = oldEnabled;
            if (slot.Contains(Event.current.mousePosition))
            {
                GUI.Box(new Rect(strip.x, strip.y - 26f, strip.width, 22f), string.Empty, CommanderUiTheme.Panel);
                GUI.Label(
                    new Rect(strip.x + 6f, strip.y - 24f, strip.width - 12f, 18f),
                    count > 0
                        ? $"Group {i + 1}: {count} units. Click or press {i + 1} to recall; select and Ctrl+{i + 1} to reassign."
                        : $"Group {i + 1} is empty. Select units and press Ctrl+{i + 1} to bind them.",
                    CommanderUiTheme.MutedLabel);
            }
        }
    }
}
