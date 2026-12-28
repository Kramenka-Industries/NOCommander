using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// The two alerts deferred by U7 (UI-3): an under-attack ping drawn on the tactical map and a unit-lost message in
/// the top bar. The server pushes both as small transient entries in <see cref="CommanderState.Alerts"/>; the client
/// shows each alert once when its id is first seen and expires it locally after a few seconds, so no clock value has
/// to cross the wire. The damage and kill hooks call <see cref="NotifyUnderAttack"/> / <see cref="NotifyUnitLost"/>.
/// Server emits, every peer displays.
/// </summary>
internal static class CommanderAlertService
{
    private const float UnderAttackCooldownSeconds = 8f;
    private const float UnderAttackPingDurationSeconds = 6f;
    private const float UnitLostDurationSeconds = 5f;

    internal sealed class ActiveAlert
    {
        internal uint AlertId;
        internal byte Kind;
        internal GlobalPosition Position;
        internal string Text = string.Empty;
        internal float ExpiresAt;
    }

    private static readonly List<ActiveAlert> active = new();
    private static readonly HashSet<uint> knownAlertIds = new();
    private static readonly Dictionary<uint, float> lastPingBySourceId = new();
    private static uint nextAlertId = 1u;
    private static bool seeded;

    internal static IReadOnlyList<ActiveAlert> Active => active;

    /// <summary>Server: queue an under-attack ping for an owned unit/building, throttled per source object.</summary>
    internal static void NotifyUnderAttack(FactionHQ? hq, uint sourceId, Vector3 localPosition)
    {
        if (hq == null || sourceId == 0u || !CommanderStateService.IsServer)
        {
            return;
        }

        float now = Time.unscaledTime;
        if (lastPingBySourceId.TryGetValue(sourceId, out float last) && now - last < UnderAttackCooldownSeconds)
        {
            return;
        }

        if (!CommanderStateService.TryGetState(hq, out CommanderState state))
        {
            return;
        }

        lastPingBySourceId[sourceId] = now;
        GlobalPosition position = localPosition.ToGlobalPosition();
        state.AddAlert(new CommanderAlertEntry
        {
            AlertId = nextAlertId++,
            Kind = CommanderAlertKind.UnderAttack,
            X = position.x,
            Y = position.y,
            Z = position.z,
        });
        state.Revision++;
        CommanderStateService.NotifyChanged(hq);
    }

    /// <summary>Server: queue a unit-lost alert for a Commander-owned unit that was destroyed.</summary>
    internal static void NotifyUnitLost(FactionHQ? hq, string? unitLabel)
    {
        if (hq == null || !CommanderStateService.IsServer || !CommanderStateService.TryGetState(hq, out CommanderState state))
        {
            return;
        }

        state.AddAlert(new CommanderAlertEntry
        {
            AlertId = nextAlertId++,
            Kind = CommanderAlertKind.UnitLost,
            Text = CommanderState.Clamp(unitLabel, CommanderState.MaxAlertTextLength),
        });
        state.Revision++;
        CommanderStateService.NotifyChanged(hq);
    }

    /// <summary>Every frame: turns new synced alerts into local timed alerts and expires old ones.</summary>
    internal static void Tick()
    {
        CommanderState? state = CommanderStateService.LocalState;
        if (state != null)
        {
            if (!seeded)
            {
                seeded = true;
                knownAlertIds.Clear();
                for (int i = 0; i < state.Alerts.Count; i++)
                {
                    knownAlertIds.Add(state.Alerts[i].AlertId);
                }
            }
            else
            {
                float now = Time.unscaledTime;
                for (int i = state.Alerts.Count - 1; i >= 0; i--)
                {
                    CommanderAlertEntry entry = state.Alerts[i];
                    if (entry.AlertId == 0u || !knownAlertIds.Add(entry.AlertId))
                    {
                        continue;
                    }

                    active.Add(new ActiveAlert
                    {
                        AlertId = entry.AlertId,
                        Kind = entry.Kind,
                        Position = new GlobalPosition(entry.X, entry.Y, entry.Z),
                        Text = entry.Text ?? string.Empty,
                        ExpiresAt = now + (entry.Kind == CommanderAlertKind.UnderAttack
                            ? UnderAttackPingDurationSeconds
                            : UnitLostDurationSeconds),
                    });
                }
            }
        }

        if (active.Count == 0)
        {
            return;
        }

        float current = Time.unscaledTime;
        for (int i = active.Count - 1; i >= 0; i--)
        {
            if (current >= active[i].ExpiresAt)
            {
                active.RemoveAt(i);
            }
        }
    }

    /// <summary>The newest unit-lost alert text while one is still showing, or empty.</summary>
    internal static string UnitLostText
    {
        get
        {
            for (int i = active.Count - 1; i >= 0; i--)
            {
                if (active[i].Kind == CommanderAlertKind.UnitLost)
                {
                    return active[i].Text;
                }
            }

            return string.Empty;
        }
    }

    /// <summary>Draws the active under-attack pings on the tactical map (in map GUI space).</summary>
    internal static void DrawMapPings(CommanderTacticalMapService? tacticalMap, Rect mapRect)
    {
        if (tacticalMap == null || active.Count == 0 || Event.current.type != EventType.Repaint)
        {
            return;
        }

        CommanderUiTheme.Ensure();
        float now = Time.unscaledTime;
        for (int i = 0; i < active.Count; i++)
        {
            ActiveAlert alert = active[i];
            if (alert.Kind != CommanderAlertKind.UnderAttack
                || !tacticalMap.TryWorldToMapGui(alert.Position, out Vector2 guiPoint))
            {
                continue;
            }

            if (!mapRect.Contains(guiPoint))
            {
                continue;
            }

            float remaining = Mathf.Clamp01((alert.ExpiresAt - now) / UnderAttackPingDurationSeconds);
            float pulse = Mathf.PingPong(now * 3f, 1f);
            float size = Mathf.Lerp(14f, 30f, pulse) + 10f * (1f - remaining);
            Rect ring = new(guiPoint.x - size * 0.5f, guiPoint.y - size * 0.5f, size, size);
            Color previous = GUI.color;
            GUI.color = new Color(1f, 0.35f, 0.25f, Mathf.Clamp01(0.4f + remaining));
            CommanderUiTheme.DrawFrame(ring, 2f);
            GUI.DrawTexture(new Rect(guiPoint.x - 3f, guiPoint.y - 3f, 6f, 6f), CommanderUiTheme.BorderTexture);
            GUI.color = previous;
        }
    }

    internal static void ResetSession()
    {
        active.Clear();
        knownAlertIds.Clear();
        lastPingBySourceId.Clear();
        nextAlertId = 1u;
        seeded = false;
    }
}
