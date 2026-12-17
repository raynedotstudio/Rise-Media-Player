using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Rise.App.Player.Playlists;

// Reads M3U, M3U8, PLS and XSPF files into the media paths they reference. Relative entries resolve against the playlist's folder.
public static class PlaylistParser
{
    public static IReadOnlyList<string> Parse(string playlistPath)
    {
        var format = PlaylistFormats.FromPath(playlistPath)
            ?? throw new NotSupportedException("Unsupported playlist format.");
        var folder = Path.GetDirectoryName(Path.GetFullPath(playlistPath)) ?? string.Empty;
        var text = File.ReadAllText(playlistPath, Encoding.UTF8);

        var entries = format switch
        {
            PlaylistFormat.Pls => ParsePls(text),
            PlaylistFormat.Xspf => ParseXspf(text),
            _ => ParseM3u(text),
        };

        var entryList = entries.ToArray();
        var resolved = entryList
            .Select(entry => Resolve(entry, folder))
            .Where(path => path is not null && MediaSource.IsSupported(path))
            .Select(path => path!)
            .ToArray();

        // Entries were listed but none could be opened, so the playlist would look empty without explanation.
        if (entryList.Length > 0 && resolved.Length == 0)
            throw new FileNotFoundException("None of the tracks in this playlist could be found.", playlistPath);
        return resolved;
    }

    private static IEnumerable<string> ParseM3u(string text) =>
        text.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'));

    private static IEnumerable<string> ParsePls(string text) =>
        text.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.StartsWith("File", StringComparison.OrdinalIgnoreCase) && line.Contains('='))
            .Select(line => line[(line.IndexOf('=') + 1)..].Trim());

    // Reads the playlist description stored in an XSPF annotation. Other formats don't carry one.
    public static string? TryReadDescription(string playlistPath)
    {
        try
        {
            if (PlaylistFormats.FromPath(playlistPath) != PlaylistFormat.Xspf) return null;
            var document = XDocument.Parse(File.ReadAllText(playlistPath, Encoding.UTF8));
            XNamespace ns = "http://xspf.org/ns/0/";
            var annotation = document.Root?.Element(ns + "annotation")?.Value?.Trim();
            return string.IsNullOrWhiteSpace(annotation) ? null : annotation;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static IEnumerable<string> ParseXspf(string text)
    {
        var document = XDocument.Parse(text);
        XNamespace ns = "http://xspf.org/ns/0/";
        return document.Descendants(ns + "location")
            .Select(location => location.Value.Trim())
            .Where(value => value.Length > 0);
    }

    // Streams are kept as given. file:// URIs are unwrapped. Other entries are local paths, which may be relative to the playlist.
    private static string? Resolve(string entry, string folder)
    {
        if (MediaSource.IsStream(entry)) return entry;
        if (entry.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) return new Uri(entry).LocalPath;

        var path = Path.IsPathRooted(entry) ? entry : Path.Combine(folder, entry);
        return File.Exists(path) ? Path.GetFullPath(path) : null;
    }
}
