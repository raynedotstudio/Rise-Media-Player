using System;
using System.Collections.Generic;
using System.Linq;
using Rise.Library;

namespace Rise.App.Player;

public enum LibrarySearchFilter
{
    All,
    Songs,
    Albums,
    Artists,
    Videos,
}

public sealed record LibrarySearchSection(LibrarySearchFilter Kind, IReadOnlyList<LibraryHubEntry> Entries);

public sealed record LibrarySearchSuggestion(string Text, LibraryHubKind Kind);

// Pure search over the library index. Results are grouped into sections, and suggestions come from the same matching.
public static class LibrarySearch
{
    private const int SuggestionLimit = 8;

    // Builds the browsable entries for each section once. Search filters these, so typing never rebuilds them.
    public static IReadOnlyDictionary<LibrarySearchFilter, IReadOnlyList<LibraryHubEntry>> BuildEntries(
        IEnumerable<IndexedMediaItem> items,
        IReadOnlySet<string> hiddenPaths)
    {
        var snapshot = items.ToList();
        return SectionKinds.ToDictionary(
            pair => pair.Section,
            pair => (IReadOnlyList<LibraryHubEntry>)LibraryHubEntries.Build(pair.Kind, snapshot, hiddenPaths).ToList());
    }

    public static IReadOnlyList<LibrarySearchSection> Search(
        IReadOnlyDictionary<LibrarySearchFilter, IReadOnlyList<LibraryHubEntry>> entries,
        string query,
        LibrarySearchFilter filter,
        LibrarySortField sortField,
        bool descending)
    {
        var term = query.Trim();
        if (term.Length == 0) return Array.Empty<LibrarySearchSection>();

        var ranked = new List<(LibrarySearchSection Section, int BestScore)>();
        foreach (var (section, _) in SectionKinds)
        {
            if (!Includes(filter, section) || !entries.TryGetValue(section, out var all)) continue;
            var matches = all.Select(entry => (Entry: entry, Score: Score(entry, term)))
                .Where(match => match.Score > 0)
                .ToList();
            if (matches.Count == 0) continue;

            // On the All filter the strongest match comes first, so exact artist hits sit above loosely related tracks.
            var sorted = LibraryHubEntries.Sort(matches.Select(match => match.Entry), sortField, descending).ToList();
            if (filter == LibrarySearchFilter.All)
                sorted = sorted.OrderByDescending(entry => Score(entry, term)).ToList();
            ranked.Add((new LibrarySearchSection(section, sorted), matches.Max(match => match.Score)));
        }

        // Stable sort keeps the fixed Songs / Albums / Artists / Videos order for equal best scores.
        return filter == LibrarySearchFilter.All
            ? ranked.OrderByDescending(item => item.BestScore).Select(item => item.Section).ToList()
            : ranked.Select(item => item.Section).ToList();
    }

    // Which sections have any match for the query, regardless of the active filter. Drives which filter tokens are enabled.
    public static IReadOnlySet<LibrarySearchFilter> AvailableFilters(
        IReadOnlyDictionary<LibrarySearchFilter, IReadOnlyList<LibraryHubEntry>> entries,
        string query)
    {
        var term = query.Trim();
        // Nothing to match against yet, so every filter stays enabled.
        if (term.Length == 0) return Enum.GetValues<LibrarySearchFilter>().ToHashSet();

        var available = new HashSet<LibrarySearchFilter>();
        foreach (var (section, _) in SectionKinds)
        {
            if (entries.TryGetValue(section, out var all) && all.Any(e => Score(e, term) > 0)) available.Add(section);
        }
        if (available.Count > 0) available.Add(LibrarySearchFilter.All);
        return available;
    }

    private static readonly (LibrarySearchFilter Section, LibraryHubKind Kind)[] SectionKinds =
    {
        (LibrarySearchFilter.Songs, LibraryHubKind.Songs),
        (LibrarySearchFilter.Albums, LibraryHubKind.Albums),
        (LibrarySearchFilter.Artists, LibraryHubKind.Artists),
        (LibrarySearchFilter.Videos, LibraryHubKind.Videos),
    };

    // Distinct titles, albums and artists that contain the query, in that order, capped for the dropdown.
    public static IReadOnlyList<LibrarySearchSuggestion> Suggest(IReadOnlyList<IndexedMediaItem> visible, string query)
    {
        var term = query.Trim();
        if (term.Length == 0) return Array.Empty<LibrarySearchSuggestion>();

        var titles = visible.Select(i => i.Title).Where(t => Contains(t, term));
        var albums = visible.Select(i => i.Album).Where(a => Contains(a, term));
        var artists = visible.Select(i => i.Artist).Where(a => Contains(a, term));

        return titles.Select(t => new LibrarySearchSuggestion(t!, LibraryHubKind.Songs))
            .Concat(albums.Select(a => new LibrarySearchSuggestion(a!, LibraryHubKind.Albums)))
            .Concat(artists.Select(a => new LibrarySearchSuggestion(a!, LibraryHubKind.Artists)))
            .GroupBy(s => (s.Text, s.Kind))
            .Select(g => g.First())
            .Take(SuggestionLimit)
            .ToList();
    }

    private static bool Includes(LibrarySearchFilter filter, LibrarySearchFilter section) =>
        filter == LibrarySearchFilter.All || filter == section;

    private static bool Matches(LibraryHubEntry entry, string term) => Score(entry, term) > 0;

    // Relevance score: an exact title beats a title prefix, which beats artist and album matches.
    private static int Score(LibraryHubEntry entry, string term)
    {
        var score = FieldScore(entry.Title, term, exact: 1000, prefix: 700, contains: 300);
        score = Math.Max(score, FieldScore(entry.Artist, term, exact: 650, prefix: 500, contains: 200));
        score = Math.Max(score, FieldScore(entry.Album, term, exact: 600, prefix: 440, contains: 180));
        score = Math.Max(score, FieldScore(entry.FileName, term, exact: 560, prefix: 400, contains: 120));
        return score;
    }

    private static int FieldScore(string? text, string term, int exact, int prefix, int contains)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var value = text.Trim();
        if (value.Equals(term, StringComparison.CurrentCultureIgnoreCase)) return exact;
        if (value.StartsWith(term, StringComparison.CurrentCultureIgnoreCase))
        {
            // A shorter title matching the same prefix is a closer match.
            var ratioBonus = (int)(100.0 * term.Length / Math.Max(term.Length, value.Length));
            return prefix + ratioBonus;
        }
        if (value.Contains(term, StringComparison.CurrentCultureIgnoreCase))
        {
            var atWordStart = value.IndexOf(" " + term, StringComparison.CurrentCultureIgnoreCase) >= 0;
            return atWordStart ? contains + 60 : contains;
        }
        return 0;
    }

    private static bool Contains(string? text, string term) =>
        !string.IsNullOrEmpty(text) && text.Contains(term, StringComparison.CurrentCultureIgnoreCase);
}
