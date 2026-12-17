using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Rise.App.Player;

/// <summary>
/// Matches an Apple album and track to the official YouTube Music album, so the studio upload is picked instead of a live or cover version.
/// </summary>
public static class YouTubeAlbumMatcher
{
    // Album titles on YouTube Music are prefixed with "Album - " in yt-dlp output.
    private const string AlbumPrefix = "Album - ";

    /// <summary>
    /// Returns the album title without the "Album - " prefix, or null when the title is not an album.
    /// </summary>
    public static string? AlbumName(string playlistTitle) =>
        playlistTitle.StartsWith(AlbumPrefix, StringComparison.Ordinal) ? playlistTitle[AlbumPrefix.Length..] : null;

    /// <summary>
    /// True when a YouTube Music album title is the Apple album name, ignoring case, punctuation and edition suffixes such as "(Deluxe Edition)".
    /// </summary>
    public static bool IsSameAlbum(string appleAlbum, string youTubeAlbum) =>
        Key(StripEdition(appleAlbum)) == Key(StripEdition(youTubeAlbum));

    // Removes a trailing "(...)" edition marker, for example "Southpaw (Deluxe Edition)".
    internal static string StripEdition(string title)
    {
        var open = title.LastIndexOf('(');
        return open > 0 && title.TrimEnd().EndsWith(')') ? title[..open] : title;
    }

    /// <summary>
    /// Returns the album track whose title matches the Apple track, or null when none does.
    /// </summary>
    public static string? FindTrackId(string appleTrack, IEnumerable<(string Id, string Title)> albumTracks)
    {
        var wanted = Key(appleTrack);
        return albumTracks.Where(track => Key(track.Title) == wanted).Select(track => track.Id).FirstOrDefault();
    }

    // Lowercase letters and digits only, so "Alone Again (Naturally)" and "alone again naturally" compare equal.
    internal static string Key(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
            if (char.IsLetterOrDigit(c)) builder.Append(char.ToLowerInvariant(c));
        return builder.ToString();
    }
}
