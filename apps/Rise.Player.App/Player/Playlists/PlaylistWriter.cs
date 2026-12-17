using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Rise.App.Player.Playlists;

// Writes a playlist file in the format given by its extension. Entries are written as absolute paths or URLs.
public static class PlaylistWriter
{
    public static void Write(string playlistPath, IReadOnlyList<string> entries, string? description = null)
    {
        var format = PlaylistFormats.FromPath(playlistPath)
            ?? throw new NotSupportedException("Unsupported playlist format.");
        File.WriteAllText(playlistPath, Render(format, entries, description), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static string Render(PlaylistFormat format, IReadOnlyList<string> entries, string? description) => format switch
    {
        PlaylistFormat.Pls => RenderPls(entries),
        PlaylistFormat.Xspf => RenderXspf(entries, description),
        _ => RenderM3u(entries),
    };

    private static string RenderM3u(IReadOnlyList<string> entries) =>
        "#EXTM3U\n" + string.Concat(entries.Select(entry => entry + "\n"));

    private static string RenderPls(IReadOnlyList<string> entries)
    {
        var builder = new StringBuilder("[playlist]\n");
        for (var i = 0; i < entries.Count; i++)
        {
            var number = i + 1;
            builder.Append($"File{number}={entries[i]}\nTitle{number}={Path.GetFileNameWithoutExtension(entries[i])}\nLength{number}=-1\n");
        }
        builder.Append($"NumberOfEntries={entries.Count}\nVersion=2\n");
        return builder.ToString();
    }

    private static string RenderXspf(IReadOnlyList<string> entries, string? description)
    {
        XNamespace ns = "http://xspf.org/ns/0/";
        var tracks = entries.Select(entry => new XElement(ns + "track", new XElement(ns + "location", ToLocation(entry))));
        var playlist = new XElement(ns + "playlist", new XAttribute("version", "1"));
        // XSPF is the only supported playlist format with a standard description field.
        if (!string.IsNullOrWhiteSpace(description))
            playlist.Add(new XElement(ns + "annotation", description.Trim()));
        playlist.Add(new XElement(ns + "trackList", tracks));
        return new XDocument(playlist).ToString();
    }

    // XSPF locations are URIs, so local paths become file:// URIs and streams are kept as given.
    private static string ToLocation(string entry) =>
        MediaSource.IsStream(entry) ? entry : new System.Uri(entry).AbsoluteUri;
}
