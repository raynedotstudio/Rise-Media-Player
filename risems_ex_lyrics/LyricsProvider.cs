using System.Collections.Generic;
using System.Threading.Tasks;

namespace Rise.Lyrics;

public sealed class LyricsProvider : ILyricsProvider
{
    public IReadOnlyList<LyricLine> ParseSynced(string text) => LrcParser.Parse(text);

    public IReadOnlyList<LyricLine> LoadLocal(string mediaPath) => LyricFileReader.Load(mediaPath);

    public void TryEmbed(string mediaPath, string syncedText) => LyricFileReader.TryEmbed(mediaPath, syncedText);

    public int GetDurationSeconds(string mediaPath) => LyricFileReader.GetDurationSeconds(mediaPath);

    public Task<string?> FetchPlainAsync(string title, string artist, string album, int durationSeconds) =>
        OnlineLyrics.TryFetchPlainAsync(title, artist, album, durationSeconds);

    public async Task<OnlineLyricsResult?> FetchUnisonAsync(string title, string artist, string album, IReadOnlyList<string>? referenceLines)
    {
        var result = await UnisonLyrics.TryFetchAsync(title, artist, album, referenceLines);
        return result == null ? null : new OnlineLyricsResult(result.Lines, "", result.Submitter, result.SubmitterKeyId, result.VideoId);
    }

    public async Task<OnlineLyricsResult?> FetchLrclibAsync(string title, string artist, string album, int durationSeconds)
    {
        var result = await OnlineLyrics.TryFetchAsync(title, artist, album, durationSeconds);
        return result == null ? null : new OnlineLyricsResult(result.Lines, result.SyncedText, "", "", "");
    }
}
