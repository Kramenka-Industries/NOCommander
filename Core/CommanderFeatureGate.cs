namespace NuclearOptionCommander;

/// <summary>
/// Which Commander features a mission gets. The full set - the docked HUD with the command panel and the bottom
/// group strip, the tactical map, radar, mobile emplacements, naval purchase and the spawn service - is on in
/// <b>every</b> mission.
///
/// <para>The old mission-name allowlist (Escalation, Terminal Control, Altercation, Confrontation, Domination) is
/// gone: it quietly demoted every other mission to "core mode", which drew only the top bar and returned before
/// the command card and the group strip - so the single-player campaign missions such as "Cold Front" showed no
/// command panel and no bottom panel at all (owner report, 2026-12-29 log: "Commander mode enabled: mission=Cold
/// Front, features=core"). <see cref="CommanderSettings.CoreModeOnly"/> brings that restriction back by hand if it
/// is ever wanted again.</para>
/// </summary>
internal static class CommanderFeatureGate
{
    internal static string MissionName { get; private set; } = string.Empty;

    internal static bool AdvancedFeaturesEnabled => !CommanderSettings.CoreModeOnly;

    internal static void RefreshMission()
    {
        MissionName = MissionManager.CurrentMission?.Name?.Trim() ?? string.Empty;
    }

    internal static void ResetSession()
    {
        MissionName = string.Empty;
    }
}
