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

        var sections = new List<LibrarySearchSection>();
        foreach (var (section, _) in SectionKinds)
        {
            if (!Includes(filter, section) || !entries.TryGetValue(section, out var all)) continue;
            var matches = all.Where(e => Matches(e, term));
            var sorted = LibraryHubEntries.Sort(matches, sortField, descending).ToList();
            if (sorted.Count > 0) sections.Add(new LibrarySearchSection(section, sorted));
        }
        return sections;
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
            if (entries.TryGetValue(section, out var all) && all.Any(e => Matches(e, term))) available.Add(section);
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

    private static bool Matches(LibraryHubEntry entry, string term) =>
        Contains(entry.Title, term) || Contains(entry.Artist, term) || Contains(entry.Album, term) || Contains(entry.FileName, term);

    private static bool Contains(string? text, string term) =>
        !string.IsNullOrEmpty(text) && text.Contains(term, StringComparison.CurrentCultureIgnoreCase);
}
