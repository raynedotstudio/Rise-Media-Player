using System;
using System.Collections.Generic;
using System.Linq;

namespace Rise.App.Player.Services;

// Remembers where each file was left so it can be resumed later.
// Positions near the start or end of a file are not stored; reopening those should start from the beginning.
internal static class ResumeStore
{
    private const long MinStoredMs = 10_000;
    private const long EndMarginMs = 30_000;
    private const long SaveStepMs = 5_000;

    private static Dictionary<string, long>? positions;

    private static IPlayerSettings Settings => PlayerSettingsStore.Instance;

    private static Dictionary<string, long> Positions => positions ??= PlayerSettingsStore.Instance.LoadResumePositions();

    internal static bool AutoResume => PlayerSettingsStore.Instance.LoadAutoResume();

    internal static void SetAutoResume(bool enabled) => PlayerSettingsStore.Instance.SaveAutoResume(enabled);

    // Returns the saved position for a file, or null when there is nothing worth resuming.
    internal static long? Get(string path)
    {
        if (string.IsNullOrEmpty(path) || !Settings.PlaybackPositionHistory) return null;
        return Positions.TryGetValue(path, out var ms) && ms >= MinStoredMs ? ms : null;
    }

    // Records the position for a file. Clears the entry when playback reached the end region or never got far enough to matter.
    internal static void Update(string path, long positionMs, long durationMs)
    {
        if (string.IsNullOrEmpty(path) || durationMs <= 0 || !Settings.PlaybackPositionHistory) return;
        var map = Positions;
        if (positionMs < MinStoredMs || positionMs > durationMs - EndMarginMs)
        {
            if (map.Remove(path)) Persist();
            return;
        }
        // Only write to settings when the position has moved noticeably, since this runs on every refresh tick.
        if (map.TryGetValue(path, out var previous) && Math.Abs(previous - positionMs) < SaveStepMs) return;
        map.Remove(path);
        map[path] = positionMs;
        Persist();
    }

    internal static void Clear(string path)
    {
        if (Positions.Remove(path)) Persist();
    }

    // Forgets every stored position, both in memory and in settings.
    internal static void ClearAll()
    {
        positions = null;
        PlayerSettingsStore.Instance.ClearResumePositions();
    }

    private static void Persist() => PlayerSettingsStore.Instance.SaveResumePositions(Positions);
}
