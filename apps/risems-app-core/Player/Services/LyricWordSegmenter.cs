using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Rise.App.Player;

// Adds spaces to lyric text that has none (e.g. "youknowidon'tbelievei") using a dictionary word list.
internal static class LyricWordSegmenter
{
    private const int MaxWordLength = 20;
    private static readonly Lazy<HashSet<string>> Words = new(LoadWords);

    internal static string AddSpaces(string text)
    {
        if (string.IsNullOrEmpty(text) || text.Any(char.IsWhiteSpace)) return text;

        var result = new List<string>();
        var n = text.Length;
        var words = Words.Value;
        // Each piece costs a fixed amount, so fewer pieces win. Non-words cost more per character than words.
        var best = new int[n + 1];
        var prev = new int[n + 1];
        for (var i = 1; i <= n; i++)
        {
            best[i] = int.MaxValue / 2;
            for (var len = Math.Min(MaxWordLength, i); len >= 1; len--)
            {
                var start = i - len;
                var piece = text[start..i].ToLowerInvariant();
                int cost;
                if (words.Contains(piece) && (len > 1 || piece == "a" || piece == "i")) cost = 1;
                else if (len == 1) cost = 10;
                else continue;
                if (best[start] + cost < best[i])
                {
                    best[i] = best[start] + cost;
                    prev[i] = start;
                }
            }
        }

        var pos = n;
        while (pos > 0)
        {
            var start = prev[pos];
            result.Add(text[start..pos]);
            pos = start;
        }
        result.Reverse();
        return string.Join(" ", result);
    }

    private static HashSet<string> LoadWords()
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Rise.App.Player.en_words.txt");
        if (stream == null) return set;
        using var reader = new StreamReader(stream);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            var word = line.Trim();
            if (word.Length > 0) set.Add(word);
        }
        return set;
    }
}
