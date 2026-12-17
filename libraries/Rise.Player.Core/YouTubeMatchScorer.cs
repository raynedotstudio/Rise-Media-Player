using System;
using System.Collections.Generic;
using System.Linq;

namespace Rise.App.Player;

/// <summary>
/// A YouTube Music search hit, with the fields the scorer uses to judge it.
/// </summary>
public sealed record YouTubeCandidate(string VideoId, string Title, TimeSpan Duration);

/// <summary>
/// Picks the search hit that is most likely the studio recording of an Apple track.
/// Live, remix, cover and karaoke versions are rejected unless the Apple title names the same variant.
/// </summary>
public static class YouTubeMatchScorer
{
    // Only a title with these words is a real variant; anything else is a reject.
    private static readonly string[] VariantWords = ["live", "remix", "cover", "karaoke", "instrumental", "acoustic", "slowed", "sped up", "nightcore", "reverb", "tribute", "edit"];

    // Apple durations are exact to the millisecond, so a studio upload of the same recording is within a couple of seconds.
    private static readonly TimeSpan DurationTolerance = TimeSpan.FromSeconds(3);

    public static string? PickBest(AppleMusicTrack track, IEnumerable<YouTubeCandidate> candidates)
    {
        var best = candidates
            .Select(candidate => (candidate, score: Score(track, candidate)))
            .Where(scored => scored.score > int.MinValue)
            .OrderByDescending(scored => scored.score)
            .FirstOrDefault();

        return best.candidate?.VideoId;
    }

    private static int Score(AppleMusicTrack track, YouTubeCandidate candidate)
    {
        var title = candidate.Title.ToLowerInvariant();
        var wanted = track.Title.ToLowerInvariant();
        if (!title.Contains(wanted, StringComparison.Ordinal)) return int.MinValue;

        var score = 0;
        foreach (var variant in VariantWords)
        {
            var inCandidate = title.Contains(variant, StringComparison.Ordinal);
            var inTrack = wanted.Contains(variant, StringComparison.Ordinal);
            if (inCandidate && !inTrack) return int.MinValue;
            if (inCandidate && inTrack) score += 10;
        }

        if (track.Duration > TimeSpan.Zero && candidate.Duration > TimeSpan.Zero)
        {
            var gap = (candidate.Duration - track.Duration).Duration();
            if (gap > DurationTolerance) return int.MinValue;
            score += 100 - (int)gap.TotalSeconds;
        }

        return score;
    }
}
