using System;
using System.Collections.Generic;
using System.Linq;

namespace Rise.App.Player;

public sealed record ChapterItem(string Title, double TimeMs, double EndMs = 0)
{
    // Start time and the span up to the next chapter, e.g. "1:02 - 3:45".
    public string TimeRange => $"{PlaybackTiming.FormatTime((long)TimeMs)} - {PlaybackTiming.FormatTime((long)EndMs)}";
}

// Time text, chapter lookup and aspect-fit rules for playback. Pure functions with no UI or mpv dependencies.
public static class PlaybackTiming
{
    // Minutes:seconds, or hours:minutes:seconds from one hour on. Negative times clamp to zero.
    public static string FormatTime(long milliseconds)
    {
        var time = TimeSpan.FromMilliseconds(Math.Max(0, milliseconds));
        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{(int)time.TotalMinutes}:{time.Seconds:00}";
    }

    // The last chapter starting at or before the position, or null before the first chapter.
    public static ChapterItem? ChapterAt(IReadOnlyList<ChapterItem> chapters, double positionMs)
    {
        ChapterItem? current = null;
        foreach (var chapter in chapters)
        {
            if (chapter.TimeMs > positionMs) break;
            current = chapter;
        }
        return current;
    }

    // The chapter to skip over while inside an intro, or null when the position is not in one.
    public static ChapterItem? IntroAt(ChapterItem? current, double positionMs) =>
        current is { EndMs: > 0 } c && IsIntroTitle(c.Title) && positionMs < c.EndMs ? c : null;

    public static bool IsIntroTitle(string title) =>
        title.Contains("intro", StringComparison.OrdinalIgnoreCase) || title.Contains("opening", StringComparison.OrdinalIgnoreCase);

    // Each chapter runs until the next one starts; the last runs to the end of the media.
    public static List<ChapterItem> WithEnds(IReadOnlyList<ChapterItem> chapters, double durationMs)
    {
        var result = new List<ChapterItem>(chapters.Count);
        for (var i = 0; i < chapters.Count; i++)
        {
            var end = i + 1 < chapters.Count ? chapters[i + 1].TimeMs : durationMs;
            result.Add(chapters[i] with { EndMs = end });
        }
        return result;
    }

    // Chapter starts as a fraction of the duration, for drawing ticks on the seek bar.
    public static double[] ChapterFractions(IEnumerable<ChapterItem> chapters, double durationMs) =>
        chapters.Select(c => c.TimeMs / durationMs).Where(r => r > 0 && r < 1).ToArray();

    // True when the video's aspect matches the area, so no letterbox or pillarbox bars show.
    public static bool VideoFitsArea(double videoAspect, double areaWidth, double areaHeight)
    {
        if (videoAspect <= 0 || areaWidth <= 0 || areaHeight <= 0) return false;
        return Math.Abs(areaWidth / areaHeight - videoAspect) / videoAspect < 0.01;
    }
}
