using System.Collections.Generic;
using System.Threading.Tasks;

namespace Rise.Lyrics;

// Implemented by the lyrics extension (.risex). The host only talks to lyrics through this interface.
public interface ILyricsProvider
{
    IReadOnlyList<LyricLine> ParseSynced(string text);

    IReadOnlyList<LyricLine> LoadLocal(string mediaPath);

    void TryEmbed(string mediaPath, string syncedText);

    int GetDurationSeconds(string mediaPath);

    Task<string?> FetchPlainAsync(string title, string artist, string album, int durationSeconds);

    Task<OnlineLyricsResult?> FetchUnisonAsync(string title, string artist, string album, IReadOnlyList<string>? referenceLines);

    Task<OnlineLyricsResult?> FetchLrclibAsync(string title, string artist, string album, int durationSeconds);
}

public sealed record OnlineLyricsResult(IReadOnlyList<LyricLine> Lines, string SyncedText, string Submitter, string SubmitterKeyId, string VideoId);
