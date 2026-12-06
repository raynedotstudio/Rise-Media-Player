using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Rise.App.Player;

internal static class DiscUri
{
    internal static IReadOnlyList<DriveInfo> GetOpticalDrives()
    {
        try { return DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.CDRom).ToArray(); }
        catch { return Array.Empty<DriveInfo>(); }
    }

    internal static DriveInfo? FindReadyDrive(bool dvd)
    {
        try
        {
            var drives = GetOpticalDrives().Where(d => d.IsReady).ToArray();
            if (drives.Length == 0) return null;

            if (dvd)
                return drives.FirstOrDefault(d => Directory.Exists(Path.Combine(d.RootDirectory.FullName, "VIDEO_TS")));

            return drives.FirstOrDefault(d =>
                !Directory.Exists(Path.Combine(d.RootDirectory.FullName, "VIDEO_TS")) &&
                (Directory.EnumerateFiles(d.RootDirectory.FullName, "*.cda").Any() ||
                 string.Equals(d.DriveFormat, "CDFS", StringComparison.OrdinalIgnoreCase)));
        }
        catch { return null; }
    }

    internal static string BuildDiscUri(bool dvd, string driveName)
    {
        var clean = driveName.TrimEnd('\\');
        return dvd ? $"dvd://?device={clean}" : $"cdda://?device={clean}";
    }

    internal static (string MpvUrl, string? Device) ParseDiscUri(string uri)
    {
        var idx = uri.IndexOf("?device=", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return (uri, null);
        var baseUri = uri[..idx];
        var device = uri[(idx + "?device=".Length)..];
        return (baseUri, string.IsNullOrWhiteSpace(device) ? null : device);
    }
}
