using System;
using System.Collections.Generic;
using System.IO;
using Rise.Library;

namespace Rise.App.Player;

public sealed class LibraryDebugRow
{
    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".mov", ".avi", ".wmv", ".webm", ".m4v", ".mpg", ".mpeg", ".flv", ".3gp", ".ts",
    };

    public static bool IsVideoExtension(string extension) => VideoExtensions.Contains(extension);

    public LibraryDebugRow(IndexedMediaItem item)
    {
        FilePath = item.Path;
        FileName = Path.GetFileName(item.Path);
        Title = item.Title ?? string.Empty;
        Artist = item.Artist ?? string.Empty;
        Album = item.Album ?? string.Empty;
        Genre = item.Genre ?? string.Empty;
        Year = item.Year == 0 ? string.Empty : item.Year.ToString();
        Duration = item.Duration.ToString(@"h\:mm\:ss");
        Extension = item.Extension;
        Size = FormatSize(item.SizeBytes);
        Modified = item.Modified.ToLocalTime().ToString("g");
        IsVideo = IsVideoExtension(item.Extension);
    }

    public string FilePath { get; }
    public string FileName { get; }
    public string Title { get; }
    public string Artist { get; }
    public string Album { get; }
    public string Genre { get; }
    public string Year { get; }
    public string Duration { get; }
    public string Extension { get; }
    public string Size { get; }
    public string Modified { get; }
    public bool IsVideo { get; }

    private static string FormatSize(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} B" : $"{value:0.##} {units[unit]}";
    }
}
