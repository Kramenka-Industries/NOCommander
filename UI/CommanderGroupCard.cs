using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The control-group strip (Ctrl+digit assigns, Shift+Ctrl+digit adds, digit recalls): ten slots above the command
/// card showing how many units each group holds, with the live count refreshed as units die. Clicking a slot
/// recalls the group, which is the mouse way to do what the number keys do - the group card is what replaced the
/// pinned-unit list. Slot order is the keyboard order: 1-9 then 0 (D40/U15).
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
            string slotKey = i < 9 ? (i + 1).ToString() : "0";
            if (GUI.Button(slot, $"{slotKey}\n{count}", style) && count > 0)
            {
                selectionService.RecallControlGroup(i);
            }

            GUI.enabled = oldEnabled;
            if (slot.Contains(Event.current.mousePosition))
            {
                // Slot 0 is the 1 key and slot 9 is the 0 key (ten control groups, D40/U15).
                string key = i < 9 ? (i + 1).ToString() : "0";
                GUI.Box(new Rect(strip.x, strip.y - 26f, strip.width, 22f), string.Empty, CommanderUiTheme.Panel);
                GUI.Label(
                    new Rect(strip.x + 6f, strip.y - 24f, strip.width - 12f, 18f),
                    count > 0
                        ? $"Group {key}: {count} units. Click or press {key} to recall; double-tap to jump there; Ctrl+{key} reassigns, Shift+Ctrl+{key} adds."
                        : $"Group {key} is empty. Select units and press Ctrl+{key} to bind them, Shift+Ctrl+{key} to add.",
                    CommanderUiTheme.MutedLabel);
            }
        }
    }
}
