using System.Collections.Generic;
using UnityEngine;

namespace NuclearOptionCommander;

/// <summary>
/// Flares (M11-E, O13, schema): four types fired from buttons under the tactical map - ATTACK, DEFENCE, HELP and a
/// custom message. A flare is a point on the ground that every teammate sees: a marker on the tactical map and in the
/// world, a smoke puff, its message in the top bar and an audio alert.
///
/// <para>Server emits, every peer displays: the intent adds a <see cref="CommanderFlareEntry"/> to the synced state
/// and the client turns each new entry into a timed local flare once - the same split as
/// <see cref="CommanderAlertService"/>, so no clock value crosses the wire and a late joiner sees the active
/// flares in the snapshot.</para>
///
/// <para>Assets: the smoke is the base game's own <c>GameAssets.contactSmoke</c> prefab and the alert is
/// <c>GameAssets.hitMarkerSound</c>, both real game assets (M11-E spike: no dedicated signal-flare prefab exists,
/// so the contact smoke is used rather than inventing art). Nothing about a flare is drawn with mod-made art beyond
/// the marker geometry the mod already uses for orders.</para>
/// </summary>
internal static class CommanderFlareService
{
    private const float FlareLifetimeSeconds = 30f;
    private const float SmokeLifetimeSeconds = 12f;
    private const float AlertVolume = 0.7f;

    /// <summary>A flare the local peer is displaying.</summary>
    internal sealed class ActiveFlare
    {
        internal uint FlareId;
        internal byte Kind;
        internal GlobalPosition Position;
        internal string Text = string.Empty;
        internal float ExpiresAt;
    }

    private static readonly List<ActiveFlare> active = new();
    private static readonly HashSet<uint> knownFlareIds = new();
    private static readonly List<GameObject> smokeInstances = new();
    private static uint nextFlareId = 1u;
    private static bool seeded;

    private static byte awaitingKind;
    private static string awaitingText = string.Empty;

    internal static IReadOnlyList<ActiveFlare> Active => active;

    /// <summary>True while the player is picking the point of a flare (the map strip is armed).</summary>
    internal static bool IsAwaitingPoint => awaitingKind != 0;

    internal static byte AwaitingKind => awaitingKind;

    /// <summary>The message the armed flare will carry (the custom text, or the type's own label).</summary>
    internal static string AwaitingText => awaitingText;

    /// <summary>Server: add a flare to the faction's synced state (M11-E).</summary>
    internal static bool TryEmit(FactionHQ hq, byte kind, float x, float y, float z, string? text, out string error)
    {
        if (hq == null || !CommanderStateService.IsServer)
        {
            error = "No faction.";
            return false;
        }

        if (kind < CommanderFlareKind.Attack || kind > CommanderFlareKind.Message)
        {
            error = "Unknown flare type.";
            return false;
        }

        if (!CommanderStateService.TryGetState(hq, out CommanderState state))
        {
            error = "No Commander state.";
            return false;
        }

        string message = string.IsNullOrEmpty(text) ? CommanderFlareKind.Describe(kind) : text!;
        state.AddFlare(new CommanderFlareEntry
        {
            FlareId = nextFlareId++,
            Kind = kind,
            X = x,
            Y = y,
            Z = z,
            Text = CommanderState.Clamp(message, CommanderState.MaxFlareTextLength),
        });
        state.Revision++;
        CommanderStateService.NotifyChanged(hq);
        error = string.Empty;
        return true;
    }

    /// <summary>Client or host: fire a flare at a point. Server shortcut on the host, intent on a client.</summary>
    internal static void RequestFlare(byte kind, GlobalPosition position, string? text)
    {
        string message = CommanderState.Clamp(text ?? string.Empty, CommanderState.MaxFlareTextLength);
        if (CommanderStateService.IsServer)
        {
            FactionHQ? hq = CommanderGameAccess.GetLocalHq();
            if (hq == null)
            {
                return;
            }

            TryEmit(hq, kind, position.x, position.y, position.z, message, out string error);
            if (!string.IsNullOrEmpty(error))
            {
                CommanderPlugin.Log.LogInfo($"Commander flare refused: {error}");
            }

            return;
        }

        CommanderNet.SendIntent(CommanderIntentKind.Flare, 0f, message, 0u, null, position, 0f, 0u, null, 0, default, kind);
    }

    /// <summary>Arms the placement for one flare type: the next map or ground click fires it.</summary>
    internal static void BeginPlacement(byte kind, string? text = null)
    {
        awaitingKind = kind;
        awaitingText = CommanderState.Clamp(text ?? string.Empty, CommanderState.MaxFlareTextLength);
    }

    internal static void CancelPlacement()
    {
        awaitingKind = 0;
        awaitingText = string.Empty;
    }

    /// <summary>
    /// Per-frame: turns new synced flares into timed local ones (playing the alert once), expires old ones and
    /// handles the placement click while a flare is armed.
    /// </summary>
    internal static void Tick(DynamicMap? dynamicMap, CommanderTacticalMapService? tacticalMap)
    {
        ReadSyncedFlares();
        ExpireFlares();
        TickPlacement(dynamicMap, tacticalMap);
    }

    private static void ReadSyncedFlares()
    {
        CommanderState? state = CommanderStateService.LocalState;
        if (state == null)
        {
            return;
        }

        if (!seeded)
        {
            // A late joiner sees the active flares without re-firing the alert for each of them.
            seeded = true;
            knownFlareIds.Clear();
            for (int i = 0; i < state.Flares.Count; i++)
            {
                knownFlareIds.Add(state.Flares[i].FlareId);
                AddLocal(state.Flares[i], playAlert: false);
            }

            return;
        }

        for (int i = state.Flares.Count - 1; i >= 0; i--)
        {
            CommanderFlareEntry entry = state.Flares[i];
            if (entry.FlareId == 0u || !knownFlareIds.Add(entry.FlareId))
            {
                continue;
            }

            AddLocal(entry, playAlert: true);
        }
    }

    private static void AddLocal(CommanderFlareEntry entry, bool playAlert)
    {
        var flare = new ActiveFlare
        {
            FlareId = entry.FlareId,
            Kind = entry.Kind,
            Position = new GlobalPosition(entry.X, entry.Y, entry.Z),
            Text = entry.Text ?? string.Empty,
            ExpiresAt = Time.unscaledTime + FlareLifetimeSeconds,
        };
        active.Insert(0, flare);

        if (playAlert)
        {
            PlayAlert(flare);
            CommanderAlertService.RegisterJumpPosition(flare.Position);
        }

        SpawnSmoke(flare);
    }

    /// <summary>The audio alert: the base game's own hit-marker ping, played flat so every teammate hears it.</summary>
    private static void PlayAlert(ActiveFlare flare)
    {
        AudioClip? clip = GameAssets.i != null ? GameAssets.i.hitMarkerSound : null;
        Camera? camera = SceneSingleton<CameraStateManager>.i?.mainCamera;
        if (clip == null || camera == null)
        {
            return;
        }

        AudioSource.PlayClipAtPoint(clip, camera.transform.position, AlertVolume);
    }

    /// <summary>The smoke: the base game's own contact-smoke prefab, dropped at the flare point and cleaned up.</summary>
    private static void SpawnSmoke(ActiveFlare flare)
    {
        GameObject? prefab = GameAssets.i != null ? GameAssets.i.contactSmoke : null;
        if (prefab == null)
        {
            return;
        }

        GameObject smoke = Object.Instantiate(prefab, flare.Position.ToLocalPosition(), Quaternion.identity);
        smokeInstances.Add(smoke);
        Object.Destroy(smoke, SmokeLifetimeSeconds);
    }

    private static void ExpireFlares()
    {
        if (active.Count == 0)
        {
            return;
        }

        float now = Time.unscaledTime;
        for (int i = active.Count - 1; i >= 0; i--)
        {
            if (now >= active[i].ExpiresAt)
            {
                active.RemoveAt(i);
            }
        }

        if (smokeInstances.Count > 0 && (active.Count == 0 || now % 5f < Time.unscaledDeltaTime))
        {
            smokeInstances.RemoveAll(instance => instance == null);
        }
    }

    /// <summary>
    /// The placement click while a flare is armed: a left click on the tactical map projects through the map, a left
    /// click on the world uses the ground point. RMB or ESC cancels, the same discipline as the other target modes.
    /// </summary>
    private static void TickPlacement(DynamicMap? dynamicMap, CommanderTacticalMapService? tacticalMap)
    {
        if (awaitingKind == 0 || CommanderPlugin.Instance?.IsCommanderModeActive != true)
        {
            return;
        }

        if (CommanderShortcutInput.IsDown(CommanderSettings.SecondaryAction) || CommanderGameInput.CancelDown)
        {
            CancelPlacement();
            return;
        }

        Vector2 mouse = Input.mousePosition;

        // A flare is a placement (left click), on the world or on a map - the docked tactical map or the fullscreen
        // one (M12-B: the map checks go through the tactical map service so both maps behave the same).
        if (tacticalMap != null
            && dynamicMap != null
            && tacticalMap.IsCursorOnMap(mouse))
        {
            if (CommanderShortcutInput.IsDown(CommanderSettings.PrimaryAction) && dynamicMap.TryGetCursorCoordinates(out GlobalPosition mapPoint))
            {
                byte kind = awaitingKind;
                string text = awaitingText;
                CancelPlacement();
                RequestFlare(kind, mapPoint, text);
            }

            return;
        }

        if (CommanderShortcutInput.IsDown(CommanderSettings.PrimaryAction)
            && CommanderOverlayUi.Instance?.ContainsScreenPoint(mouse) != true
            && CommanderGameAccess.TryRaycastWorldPosition(mouse, out GlobalPosition worldPoint))
        {
            byte kind = awaitingKind;
            string text = awaitingText;
            CancelPlacement();
            RequestFlare(kind, worldPoint, text);
        }
    }

    /// <summary>The flare colour, so the four types read apart on the map and in the world.</summary>
    internal static Color ColorFor(byte kind)
    {
        return kind switch
        {
            CommanderFlareKind.Attack => new Color(0.95f, 0.35f, 0.25f, 0.95f),
            CommanderFlareKind.Defence => new Color(0.35f, 0.65f, 0.95f, 0.95f),
            CommanderFlareKind.Help => new Color(0.95f, 0.8f, 0.25f, 0.95f),
            _ => new Color(0.85f, 0.85f, 0.85f, 0.95f),
        };
    }

    /// <summary>Coloured ping rings for the active flares on the tactical map (map GUI space).</summary>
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
            ActiveFlare flare = active[i];
            if (!tacticalMap.TryWorldToMapGui(flare.Position, out Vector2 guiPoint) || !mapRect.Contains(guiPoint))
            {
                continue;
            }

            float remaining = Mathf.Clamp01((flare.ExpiresAt - now) / FlareLifetimeSeconds);
            float size = Mathf.Lerp(10f, 22f, remaining);
            Rect ring = new(guiPoint.x - size * 0.5f, guiPoint.y - size * 0.5f, size, size);
            Color previous = GUI.color;
            GUI.color = ColorFor(flare.Kind);
            CommanderUiTheme.DrawFrame(ring, 2f);
            GUI.DrawTexture(new Rect(guiPoint.x - 2f, guiPoint.y - 2f, 4f, 4f), CommanderUiTheme.BorderTexture);
            GUI.color = previous;
        }
    }

    /// <summary>The newest active flare's point, for the `Space` jump (M11-E).</summary>
    internal static bool TryGetLatestPosition(out GlobalPosition position)
    {
        position = default;
        if (active.Count == 0)
        {
            return false;
        }

        position = active[0].Position;
        return true;
    }

    /// <summary>World markers for the active flares: a vertical beacon with the flare's label, drawn like an order marker.</summary>
    internal static void DrawWorld()
    {
        if (active.Count == 0 || Event.current.type != EventType.Repaint)
        {
            return;
        }

        Camera? camera = SceneSingleton<CameraStateManager>.i?.mainCamera;
        if (camera == null)
        {
            return;
        }

        CommanderUiTheme.Ensure();
        float now = Time.unscaledTime;
        for (int i = 0; i < active.Count; i++)
        {
            ActiveFlare flare = active[i];
            Vector3 world = flare.Position.ToLocalPosition();
            Vector3 baseScreen = camera.WorldToScreenPoint(world);
            Vector3 topScreen = camera.WorldToScreenPoint(world + Vector3.up * 120f);
            if (baseScreen.z <= 0f || topScreen.z <= 0f)
            {
                continue;
            }

            Color color = ColorFor(flare.Kind);
            float remaining = Mathf.Clamp01((flare.ExpiresAt - now) / FlareLifetimeSeconds);
            color.a = Mathf.Clamp01(0.35f + remaining * 0.65f);

            Vector2 from = CommanderUiScale.ScreenToGui(baseScreen);
            Vector2 to = CommanderUiScale.ScreenToGui(topScreen);
            if (CommanderUiScale.IsFinite(from.x) && CommanderUiScale.IsFinite(from.y)
                && CommanderUiScale.IsFinite(to.x) && CommanderUiScale.IsFinite(to.y))
            {
                DrawSegment(from, to, color);
            }

            string label = $"{CommanderFlareKind.Describe(flare.Kind)}  {flare.Text}";
            Vector2 labelPoint = CommanderUiScale.ScreenToGui(topScreen);
            GUIStyle style = CommanderUiTheme.MutedLabel;
            float width = Mathf.Max(120f, style.CalcSize(new GUIContent(label)).x + 14f);
            Rect box = new(labelPoint.x - width * 0.5f, labelPoint.y - 20f, width, 20f);
            Color previous = GUI.color;
            GUI.color = color;
            GUI.Box(box, string.Empty, CommanderUiTheme.Panel);
            CommanderUiTheme.DrawFrame(box, 1f);
            GUI.color = previous;
            GUI.Label(box, label, CommanderUiTheme.MutedLabel);
        }
    }

    private static void DrawSegment(Vector2 from, Vector2 to, Color color)
    {
        Vector2 delta = to - from;
        float length = delta.magnitude;
        if (length < 1f)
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

        Color previous = GUI.color;
        GUI.color = color;
        GUI.matrix = rotated;
        GUI.DrawTexture(new Rect(0f, -1f, length, 2f), CommanderUiTheme.BorderTexture);
        GUI.matrix = saved;
        GUI.color = previous;
    }

    internal static void ResetSession()
    {
        active.Clear();
        knownFlareIds.Clear();
        smokeInstances.Clear();
        nextFlareId = 1u;
        seeded = false;
        awaitingKind = 0;
        awaitingText = string.Empty;
    }
}
