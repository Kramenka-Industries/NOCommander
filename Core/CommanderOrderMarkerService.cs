using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Transient order-confirmation markers beyond the persistent MOVE line/RALLY marker (UI-3): a small registry keyed
/// by order kind that the world marker renderer draws for a few seconds at the target point (RECYCLE, REINFORCE,
/// and any later order that wants the same feedback). Purely local: markers are a response to the local player's own
/// input, so they need no synced state and expire on their own.
/// </summary>
internal static class CommanderOrderMarkerService
{
    private const int MaxMarkers = 24;

    internal sealed class Marker
    {
        internal string Label = string.Empty;
        internal GlobalPosition Position;
        internal Color Color;
        internal float ExpiresAt;
        internal Unit? Source;
    }

    private static readonly List<Marker> markers = new();

    internal static IReadOnlyList<Marker> Active => markers;

    /// <summary>Adds a marker at an order target, optionally drawing a line from the issuing unit.</summary>
    internal static void Add(string label, GlobalPosition position, Color color, float durationSeconds, Unit? source)
    {
        if (string.IsNullOrEmpty(label) || durationSeconds <= 0f)
        {
            return;
        }

        markers.Add(new Marker
        {
            Label = label,
            Position = position,
            Color = color,
            ExpiresAt = Time.unscaledTime + durationSeconds,
            Source = source,
        });

        if (markers.Count > MaxMarkers)
        {
            markers.RemoveAt(0);
        }
    }

    internal static void Tick()
    {
        if (markers.Count == 0)
        {
            return;
        }

        float now = Time.unscaledTime;
        for (int i = markers.Count - 1; i >= 0; i--)
        {
            Marker marker = markers[i];
            if (now >= marker.ExpiresAt || (marker.Source != null && marker.Source.disabled))
            {
                markers.RemoveAt(i);
            }
        }
    }

    internal static void ResetSession()
    {
        markers.Clear();
    }
}
