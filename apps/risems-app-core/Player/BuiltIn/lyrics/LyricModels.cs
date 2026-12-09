using System;
using System.Collections.Generic;

namespace Rise.Lyrics;

public sealed class LyricWord
{
    public LyricWord(long timeMs, string text)
    {
        TimeMs = timeMs;
        Text = text;
    }

    public long TimeMs { get; }
    public string Text { get; }
}

public sealed class LyricLine
{
    public LyricLine(long timeMs, string text, bool hasTimestamp = true, IReadOnlyList<LyricWord>? words = null)
    {
        TimeMs = timeMs;
        Text = text;
        HasTimestamp = hasTimestamp;
        Words = words ?? Array.Empty<LyricWord>();
    }

    public long TimeMs { get; }
    public string Text { get; }
    public bool HasTimestamp { get; }
    public IReadOnlyList<LyricWord> Words { get; }
    public bool HasWordTiming => Words.Count > 0;
}
