using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Rise.App.Player;

public sealed record CdLookupTrack(string Title, string Artist);

public sealed record CdLookupRelease(string ReleaseId, string Title, string Artist, string Genre, uint Year,
    IReadOnlyList<CdLookupTrack> Tracks, bool HasFrontArt);

// Parses the MusicBrainz disc ID lookup response and picks the release and media that match the disc.
public static class CdMetadataParser
{
    public static CdLookupRelease? ParseMusicBrainzDiscId(string json, string discId, int expectedTrackCount)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("releases", out var releases) ||
            releases.ValueKind != JsonValueKind.Array) return null;

        CdLookupRelease? best = null;
        var bestScore = int.MinValue;
        foreach (var release in releases.EnumerateArray())
        {
            var releaseArtist = ReadArtistCredit(release);
            var tracks = SelectMediaTracks(release, discId, expectedTrackCount, releaseArtist, out var matchedDisc);
            if (tracks is null) continue;

            var score = (matchedDisc ? 4 : 0) + (IsOfficial(release) ? 2 : 0) + (HasFrontArtwork(release) ? 1 : 0);
            if (score <= bestScore) continue;
            bestScore = score;
            best = BuildRelease(release, tracks, releaseArtist);
        }
        return best;
    }

    private static CdLookupRelease BuildRelease(JsonElement release, IReadOnlyList<CdLookupTrack> tracks, string releaseArtist)
    {
        var releaseGroup = GetObject(release, "release-group");
        var title = FirstNonEmpty(GetString(release, "title"), releaseGroup is { } group ? GetString(group, "title") : "");
        var year = ReadYear(GetString(release, "date"),
            releaseGroup is { } groupForYear ? GetString(groupForYear, "first-release-date") : "");
        var genre = ReadGenre(release) ?? (releaseGroup is { } groupForGenre ? ReadGenre(groupForGenre) : null) ?? "";
        return new CdLookupRelease(GetString(release, "id"), title, releaseArtist, genre, year, tracks, HasFrontArtwork(release));
    }

    private static List<CdLookupTrack>? SelectMediaTracks(JsonElement release, string discId,
        int expectedTracks, string releaseArtist, out bool matchedDisc)
    {
        matchedDisc = false;
        if (!release.TryGetProperty("media", out var media) || media.ValueKind != JsonValueKind.Array) return null;

        List<CdLookupTrack>? matchedTracks = null;
        List<CdLookupTrack>? fallback = null;
        foreach (var item in media.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var trackCount = GetInt(item, "track-count") ?? 0;
            var discMatches = MediaHasDisc(item, discId);
            if (!discMatches && trackCount != expectedTracks) continue;

            var tracks = ReadTracks(item, releaseArtist);
            if (tracks is null || tracks.Count == 0) continue;
            if (discMatches)
            {
                matchedTracks ??= tracks;
                if (tracks.Count == expectedTracks) break;
            }
            else if (fallback is null && tracks.Count == expectedTracks)
            {
                fallback = tracks;
            }
        }
        if (matchedTracks is not null)
        {
            matchedDisc = true;
            return matchedTracks;
        }
        return fallback;
    }

    private static bool MediaHasDisc(JsonElement media, string discId)
    {
        if (!media.TryGetProperty("discs", out var discs) || discs.ValueKind != JsonValueKind.Array) return false;
        foreach (var disc in discs.EnumerateArray())
        {
            if (disc.ValueKind == JsonValueKind.Object && string.Equals(GetString(disc, "id"), discId, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static List<CdLookupTrack>? ReadTracks(JsonElement media, string releaseArtist)
    {
        if (!media.TryGetProperty("tracks", out var tracks) || tracks.ValueKind != JsonValueKind.Array) return null;
        var ordered = tracks.EnumerateArray()
            .Where(track => track.ValueKind == JsonValueKind.Object)
            .OrderBy(track => GetInt(track, "position") ?? 0)
            .ToList();
        var result = new List<CdLookupTrack>(ordered.Count);
        foreach (var track in ordered)
        {
            var title = GetString(track, "title");
            var recording = GetObject(track, "recording");
            if (title.Length == 0 && recording is { } recordingForTitle) title = GetString(recordingForTitle, "title");
            var artist = ReadArtistCredit(track);
            if (artist.Length == 0 && recording is { } recordingForArtist) artist = ReadArtistCredit(recordingForArtist);
            result.Add(new CdLookupTrack(title, artist.Length > 0 ? artist : releaseArtist));
        }
        return result;
    }

    private static string ReadArtistCredit(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty("artist-credit", out var credits) || credits.ValueKind != JsonValueKind.Array)
            return "";
        var builder = new StringBuilder();
        foreach (var credit in credits.EnumerateArray())
        {
            if (credit.ValueKind != JsonValueKind.Object) continue;
            var name = GetString(credit, "name");
            if (name.Length == 0 && GetObject(credit, "artist") is { } artist) name = GetString(artist, "name");
            builder.Append(name);
            builder.Append(GetString(credit, "joinphrase"));
        }
        return builder.ToString().Trim();
    }

    private static string? ReadGenre(JsonElement element)
    {
        if (!element.TryGetProperty("genres", out var genres) || genres.ValueKind != JsonValueKind.Array) return null;
        string? best = null;
        var bestCount = -1;
        foreach (var genre in genres.EnumerateArray())
        {
            if (genre.ValueKind != JsonValueKind.Object) continue;
            var name = GetString(genre, "name");
            if (name.Length == 0) continue;
            var count = GetInt(genre, "count") ?? 0;
            if (count <= bestCount) continue;
            bestCount = count;
            best = name;
        }
        return best;
    }

    private static uint ReadYear(params string[] dates)
    {
        foreach (var date in dates)
        {
            if (date.Length >= 4 && uint.TryParse(date.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var year))
                return year;
        }
        return 0;
    }

    private static bool IsOfficial(JsonElement release) =>
        string.Equals(GetString(release, "status"), "Official", StringComparison.OrdinalIgnoreCase);

    private static bool HasFrontArtwork(JsonElement release) =>
        GetObject(release, "cover-art-archive") is { } archive &&
        archive.TryGetProperty("front", out var front) && front.ValueKind == JsonValueKind.True;

    private static JsonElement? GetObject(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object
            ? value
            : null;

    private static string GetString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    private static int? GetInt(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "";
}
