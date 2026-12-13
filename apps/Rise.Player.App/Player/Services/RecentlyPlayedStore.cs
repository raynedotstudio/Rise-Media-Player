using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Rise.App.Player.Services;
using Windows.Storage;

namespace Rise.App.Player;

public sealed record RecentlyPlayedItem(string Path, string Title, string Artist, string Album, bool IsVideo)
{
    public string Subtitle => string.Join(" \u00B7 ", new[] { Artist, Album }.Where(s => !string.IsNullOrWhiteSpace(s)));

    public string Glyph => IsVideo ? "\uE714" : "\uE8D6";

    public Microsoft.UI.Xaml.Visibility SubtitleVisibility =>
        string.IsNullOrEmpty(Subtitle) ? Microsoft.UI.Xaml.Visibility.Collapsed : Microsoft.UI.Xaml.Visibility.Visible;
}

internal static class RecentlyPlayedStore
{
    private const string Key = "Player.RecentlyPlayed";
    private const int MaxItems = 12;
    private const char FieldSeparator = '\t';
    private const char RecordSeparator = '\n';

    internal static IReadOnlyList<RecentlyPlayedItem> Load()
    {
        try
        {
            if (!PlayerSettingsStore.Instance.ShowRecentMedia) return Array.Empty<RecentlyPlayedItem>();
            if (ApplicationData.Current.LocalSettings.Values[Key] is not string raw || raw.Length == 0)
                return Array.Empty<RecentlyPlayedItem>();

            return raw.Split(RecordSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Select(Parse)
                .Where(item => item != null)
                .Select(item => item!)
                .Take(MaxItems)
                .ToArray();
        }
        catch
        {
            return Array.Empty<RecentlyPlayedItem>();
        }
    }

    internal static void Record(MediaProperties properties)
    {
        if (!PlayerSettingsStore.Instance.ShowRecentMedia) return;
        if (properties.IsStream || string.IsNullOrWhiteSpace(properties.Path)) return;
        if (MediaSource.IsDisc(properties.Path)) return;

        try
        {
            var existing = Load();
            var item = new RecentlyPlayedItem(
                properties.Path,
                string.IsNullOrWhiteSpace(properties.Title) ? Path.GetFileNameWithoutExtension(properties.Path) : properties.Title,
                properties.Artist ?? "",
                properties.Album ?? "",
                properties.IsVideo);

            var updated = new List<RecentlyPlayedItem> { item };
            updated.AddRange(existing.Where(e => !string.Equals(e.Path, item.Path, StringComparison.OrdinalIgnoreCase)));
            if (updated.Count > MaxItems) updated.RemoveRange(MaxItems, updated.Count - MaxItems);

            ApplicationData.Current.LocalSettings.Values[Key] = string.Join(RecordSeparator, updated.Select(Format));
        }
        catch
        {
        }
    }

    internal static void Clear()
    {
        try { ApplicationData.Current.LocalSettings.Values.Remove(Key); }
        catch (Exception ex) { AppLog.Append("settings.log", $"Could not clear recently played: {ex}"); }
    }

    internal static void Remove(RecentlyPlayedItem item)
    {
        try
        {
            var remaining = Load()
                .Where(e => !string.Equals(e.Path, item.Path, StringComparison.OrdinalIgnoreCase))
                .Select(Format)
                .ToArray();

            if (remaining.Length == 0)
                ApplicationData.Current.LocalSettings.Values.Remove(Key);
            else
                ApplicationData.Current.LocalSettings.Values[Key] = string.Join(RecordSeparator, remaining);
        }
        catch
        {
        }
    }

    private static string Format(RecentlyPlayedItem item) =>
        string.Join(FieldSeparator, Escape(item.Path), Escape(item.Title), Escape(item.Artist), Escape(item.Album),
            item.IsVideo ? "1" : "0");

    private static RecentlyPlayedItem? Parse(string line)
    {
        var parts = line.Split(FieldSeparator);
        // Entries saved before album was added have 4 fields.
        if (parts.Length == 4)
            return new RecentlyPlayedItem(Unescape(parts[0]), Unescape(parts[1]), Unescape(parts[2]), "", parts[3] == "1");
        // Older 6-field entries also carried an artwork path, which is no longer used and is ignored.
        if (parts.Length != 5 && parts.Length != 6) return null;
        return new RecentlyPlayedItem(Unescape(parts[0]), Unescape(parts[1]), Unescape(parts[2]), Unescape(parts[3]),
            parts[4] == "1");
    }

    // Tabs and newlines would break the record format, so they are stored as escape sequences.
    private static string Escape(string value) =>
        value.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n").Replace("\r", "\\r");

    private static string Unescape(string value) =>
        value.Replace("\\r", "\r").Replace("\\n", "\n").Replace("\\t", "\t").Replace("\\\\", "\\");
}
