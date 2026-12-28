using System.Text;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The always-on info bar (U1, U7, D21): Commander cash with the income preview, the Commander score, the three
/// caps (D25), the newest cash-flow lines, the two production alert badges plus the transient unit-lost alert
/// (UI-3). The only controls are REINFORCE (quick reinforce panel, UI-3), SETTINGS and EXIT, because the CMD panel
/// they lived in is retired.
/// </summary>
internal sealed class CommanderTopBar
{
    private const float SettingsWidth = 78f;
    private const float ExitWidth = 58f;
    private const float ReinforceWidth = 92f;

    private readonly StringBuilder builder = new();
    private bool alertReserveFull;
    private bool alertOutOfCash;
    private string unitLostText = string.Empty;

    internal void Draw(System.Action toggleSettings, System.Action exitCommander, System.Action toggleReinforce)
    {
        Rect bar = CommanderHudLayout.TopBar;
        GUI.Box(bar, string.Empty, CommanderUiTheme.Panel);

        CommanderState? state = CommanderStateService.LocalState;
        FactionHQ? hq = CommanderGameAccess.GetLocalHq();
        float x = 10f;
        unitLostText = CommanderAlertService.UnitLostText;

        if (state == null)
        {
            alertReserveFull = false;
            alertOutOfCash = false;
            GUI.Label(new Rect(x, bar.y + 6f, 460f, 22f), "COMMANDER  |  no faction", CommanderUiTheme.MutedLabel);
        }
        else
        {
            float income = CommanderEconomyService.ComputeIncome(hq);
            float next = CommanderEconomyService.SecondsUntilNextIncome(hq);
            string cash = $"CASH {state.Cash:0}";
            GUI.Label(new Rect(x, bar.y + 6f, 110f, 22f), cash, CommanderUiTheme.Header);
            x += 112f;
            GUI.Label(
                new Rect(x, bar.y + 7f, 150f, 20f),
                next > 0f ? $"+{income:0.##} in {next:0}s" : $"+{income:0.##} per payout",
                CommanderUiTheme.MutedLabel);
            x += 158f;

            GUI.Label(new Rect(x, bar.y + 7f, 96f, 20f), $"SCORE {state.CommanderScore:0}", CommanderUiTheme.MutedLabel);
            x += 104f;

            x = DrawCaps(bar, state, x);
            DrawFeed(bar, state, x);
            UpdateAlerts(state);
            x = DrawAlerts(bar, x);
        }

        float right = CommanderHudLayout.TopBar.xMax;
        if (toggleReinforce != null
            && GUI.Button(
                new Rect(right - ExitWidth - SettingsWidth - ReinforceWidth - 12f, bar.y + 5f, ReinforceWidth, 24f),
                "REINFORCE",
                CommanderUiTheme.Button))
        {
            toggleReinforce();
        }

        if (toggleSettings != null
            && GUI.Button(new Rect(right - ExitWidth - SettingsWidth - 8f, bar.y + 5f, SettingsWidth, 24f), "SETTINGS", CommanderUiTheme.Button))
        {
            toggleSettings();
        }

        if (exitCommander != null
            && GUI.Button(new Rect(right - ExitWidth - 4f, bar.y + 5f, ExitWidth, 24f), "EXIT", CommanderUiTheme.DangerButton))
        {
            exitCommander();
        }
    }

    private static float DrawCaps(Rect bar, CommanderState state, float x)
    {
        string caps = $"RESERVE {state.ReserveTotal}/{CommanderCapService.ReserveCap}"
            + $"   UNITS {state.ActiveUnitCount}/{CommanderCapService.ActiveUnitCap}"
            + $"   BLD {state.BuildingCount}/{CommanderCapService.BuildingCap}";
        bool atCap = state.ReserveTotal >= CommanderCapService.ReserveCap;
        GUI.Label(new Rect(x, bar.y + 7f, 300f, 20f), caps, atCap ? CommanderUiTheme.Header : CommanderUiTheme.MutedLabel);
        return x + 308f;
    }

    private void DrawFeed(Rect bar, CommanderState state, float x)
    {
        if (state.Transactions.Count == 0)
        {
            return;
        }

        builder.Clear();
        int count = Mathf.Min(2, state.Transactions.Count);
        for (int i = 0; i < count; i++)
        {
            CommanderTransactionEntry entry = state.Transactions[i];
            if (builder.Length > 0)
            {
                builder.Append("   ");
            }

            builder.Append(entry.Amount >= 0f ? '+' : '-')
                .Append(Mathf.Abs(entry.Amount).ToString("0.#"))
                .Append(' ')
                .Append(entry.Text);
        }

        float width = Mathf.Max(120f, CommanderUiScale.Width - x - 350f);
        GUI.Label(new Rect(x, bar.y + 8f, width, 20f), builder.ToString(), CommanderUiTheme.MutedLabel);
    }

    /// <summary>The two production alerts (U7) and the transient unit-lost alert (UI-3).</summary>
    private void UpdateAlerts(CommanderState state)
    {
        alertReserveFull = state.ReserveTotal >= CommanderCapService.ReserveCap;
        alertOutOfCash = false;
        for (int i = 0; i < state.Factories.Count; i++)
        {
            if (state.Factories[i].IsPaused)
            {
                // A paused factory is either broke or capped; distinguish by the wallet.
                alertOutOfCash |= state.Cash < 1f;
            }
        }

        unitLostText = CommanderAlertService.UnitLostText;
    }

    private float DrawAlerts(Rect bar, float x)
    {
        float labelRight = CommanderUiScale.Width - 250f;
        float badgeX = labelRight;
        if (alertOutOfCash)
        {
            badgeX -= 96f;
            GUI.Box(new Rect(badgeX, bar.y + 6f, 92f, 22f), "OUT OF CASH", CommanderUiTheme.DangerButton);
        }

        if (alertReserveFull)
        {
            badgeX -= 110f;
            GUI.Box(new Rect(badgeX, bar.y + 6f, 104f, 22f), "RESERVE FULL", CommanderUiTheme.DangerButton);
        }

        if (!string.IsNullOrEmpty(unitLostText))
        {
            string text = $"UNIT LOST: {unitLostText}";
            float width = Mathf.Min(220f, 16f + text.Length * 7f);
            badgeX -= width + 8f;
            GUI.Box(new Rect(badgeX, bar.y + 6f, width, 22f), text, CommanderUiTheme.DangerButton);
        }

        return badgeX;
    }
}
