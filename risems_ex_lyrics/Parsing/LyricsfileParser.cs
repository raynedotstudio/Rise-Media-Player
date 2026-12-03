using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Rise.Lyrics;

// Reads the subset of the Lyricsfile YAML format needed for timing: lines[].text/start_ms and lines[].words[].text/start_ms.
public static class LyricsfileParser
{
    public static IReadOnlyList<LyricLine> Parse(string? yaml)
    {
        var lines = new List<LyricLine>();
        if (string.IsNullOrWhiteSpace(yaml)) return lines;

        int lineDash = -1;
        string? currentText = null;
        long currentStart = 0;
        List<LyricWord> currentWords = new();
        Dictionary<string, string>? item = null;
        bool itemIsWord = false;

        void FlushLine()
        {
            if (currentText == null) return;
            var text = currentText.Trim();
            if (text.Length > 0)
                lines.Add(new LyricLine(currentStart, text, true, currentWords.Count > 0 ? currentWords.ToArray() : null));
            currentText = null;
            currentWords = new List<LyricWord>();
        }

        void FlushItem()
        {
            if (item == null) return;
            if (item.TryGetValue("text", out var text) && item.TryGetValue("start_ms", out var startRaw) &&
                long.TryParse(startRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var start))
            {
                if (itemIsWord)
                {
                    currentWords.Add(new LyricWord(start, text));
                }
                else
                {
                    FlushLine();
                    currentText = text;
                    currentStart = start;
                }
            }
            else if (!itemIsWord && item.TryGetValue("text", out var lineText))
            {
                FlushLine();
                currentText = lineText;
                currentStart = 0;
            }
            item = null;
        }

        foreach (var raw in yaml.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None))
        {
            var trimmed = raw.TrimEnd();
            var content = trimmed.TrimStart();
            if (content.Length == 0 || content.StartsWith('#')) continue;
            var indent = trimmed.Length - content.Length;

            bool isDash = content.StartsWith("- ", StringComparison.Ordinal) || content == "-";
            if (isDash)
            {
                FlushItem();
                itemIsWord = lineDash >= 0 && indent > lineDash;
                if (!itemIsWord) lineDash = indent;
                item = new Dictionary<string, string>(StringComparer.Ordinal);
                content = content.Length > 2 ? content[2..].TrimStart() : "";
            }

            if (item == null) continue;
            var colon = content.IndexOf(':');
            if (colon <= 0) continue;
            var key = content[..colon].Trim();
            var value = content[(colon + 1)..].Trim();
            if (value.Length == 0) continue;
            item[key] = Unquote(value);
        }

        FlushItem();
        FlushLine();
        return lines.OrderBy(l => l.TimeMs).ToArray();
    }

    private static string Unquote(string value)
    {
        if (value.Length >= 2 && value[0] == '\'' && value[^1] == '\'')
            return value[1..^1].Replace("''", "'");
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            return value[1..^1].Replace("\\\"", "\"").Replace("\\\\", "\\");
        return value;
    }
}
