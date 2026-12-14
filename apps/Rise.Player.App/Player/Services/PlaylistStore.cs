using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Windows.Storage;

namespace Rise.App.Player.Services;

// A saved playlist is a reference to a playlist file on disk. The store keeps only the name and path, not the tracks.
public sealed record SavedPlaylist(string Name, string FilePath);

// A playlist card's summary. Track count and runtime come from the playlist file and the library index.
public sealed record PlaylistSummary(SavedPlaylist Playlist, int TrackCount, TimeSpan Duration)
{
    public string Name => Playlist.Name;
}

// Persists saved playlists in local settings, one per line as tab-separated name and path.
internal static class PlaylistStore
{
    private const string Key = "Library.SavedPlaylists";
    private const char FieldSeparator = '\t';
    private const char RecordSeparator = '\n';

    public static event Action? Changed;

    // Playlists created inside the app are written here. Imported playlists keep their original location.
    public static string FolderPath => Path.Combine(ApplicationData.Current.LocalFolder.Path, "Playlists");

    public static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return clean.Length == 0 ? "Playlist" : clean;
    }

    public static IReadOnlyList<SavedPlaylist> Load()
    {
        try
        {
            if (ApplicationData.Current.LocalSettings.Values[Key] is not string raw || raw.Length == 0)
                return Array.Empty<SavedPlaylist>();

            return raw.Split(RecordSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Select(Parse)
                .Where(playlist => playlist is not null)
                .Select(playlist => playlist!)
                .ToArray();
        }
        catch (Exception ex)
        {
            AppLog.Append("settings.log", $"Could not load playlists: {ex}");
            return Array.Empty<SavedPlaylist>();
        }
    }

    public static void Add(SavedPlaylist playlist)
    {
        var playlists = Load().Where(existing => !string.Equals(existing.FilePath, playlist.FilePath, StringComparison.OrdinalIgnoreCase)).Append(playlist);
        Save(playlists);
    }

    public static void Remove(SavedPlaylist playlist)
    {
        Save(Load().Where(existing => !string.Equals(existing.FilePath, playlist.FilePath, StringComparison.OrdinalIgnoreCase)));
    }

    // Renames the saved reference only. The playlist file keeps its path, so files on disk are untouched.
    public static void Rename(SavedPlaylist playlist, string name)
    {
        Save(Load().Select(existing => string.Equals(existing.FilePath, playlist.FilePath, StringComparison.OrdinalIgnoreCase)
            ? existing with { Name = name }
            : existing));
    }

    private static void Save(IEnumerable<SavedPlaylist> playlists)
    {
        try
        {
            var lines = playlists.Select(p => $"{p.Name}{FieldSeparator}{p.FilePath}").ToArray();
            if (lines.Length == 0) ApplicationData.Current.LocalSettings.Values.Remove(Key);
            else ApplicationData.Current.LocalSettings.Values[Key] = string.Join(RecordSeparator, lines);
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            AppLog.Append("settings.log", $"Could not save playlists: {ex}");
        }
    }

    private static SavedPlaylist? Parse(string line)
    {
        var separator = line.IndexOf(FieldSeparator);
        if (separator <= 0 || separator == line.Length - 1) return null;
        return new SavedPlaylist(line[..separator], line[(separator + 1)..]);
    }
}
