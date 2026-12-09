using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Rise.App.Player;

internal static class DiscHelper
{
    internal static IReadOnlyList<DriveInfo> GetOpticalDrives()
    {
        try { return DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.CDRom).ToArray(); }
        catch { return Array.Empty<DriveInfo>(); }
    }

    internal static bool IsDvd(DriveInfo drive) => Directory.Exists(Path.Combine(drive.RootDirectory.FullName, "VIDEO_TS"));

    internal static bool IsBluRay(DriveInfo drive) => Directory.Exists(Path.Combine(drive.RootDirectory.FullName, "BDMV"));

    internal static bool IsVideoDisc(DriveInfo drive) => IsDvd(drive) || IsBluRay(drive);

    // Finds a ready DVD or Blu-ray drive when dvd is true, otherwise a ready audio CD drive.
    internal static DriveInfo? FindReadyDrive(bool dvd)
    {
        try
        {
            var drives = GetOpticalDrives().Where(d => d.IsReady).ToArray();
            if (drives.Length == 0) return null;

            if (dvd)
                return drives.FirstOrDefault(IsVideoDisc);

            return drives.FirstOrDefault(d =>
                !IsVideoDisc(d) &&
                (Directory.EnumerateFiles(d.RootDirectory.FullName, "*.cda").Any() ||
                 string.Equals(d.DriveFormat, "CDFS", StringComparison.OrdinalIgnoreCase)));
        }
        catch { return null; }
    }

    internal static string BuildDiscUri(bool dvd, string driveName) => BuildDiscUri(dvd ? DiscKind.Dvd : DiscKind.AudioCd, driveName);

    internal static string BuildDiscUri(DiscKind kind, string driveName)
    {
        var clean = driveName.TrimEnd('\\');
        return kind switch
        {
            DiscKind.Dvd => $"dvd://?device={clean}",
            DiscKind.BluRay => $"bd://?device={clean}",
            _ => $"cdda://?device={clean}",
        };
    }

    internal enum DiscKind { AudioCd, Dvd, BluRay }

    internal static (string MpvUrl, string? Device) ParseDiscUri(string uri)
    {
        var idx = uri.IndexOf("?device=", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return (uri, null);
        var baseUri = uri[..idx];
        var device = uri[(idx + "?device=".Length)..];
        return (baseUri, string.IsNullOrWhiteSpace(device) ? null : device);
    }

    internal static string? TryResolveActivationTarget(string arg)
    {
        if (string.IsNullOrWhiteSpace(arg)) return null;
        var trimmed = arg.Trim().Trim('"');
        if (MediaSource.IsDisc(trimmed) || MediaSource.IsStream(trimmed)) return trimmed;

        if (trimmed.EndsWith(".cda", StringComparison.OrdinalIgnoreCase))
        {
            var root = Path.GetPathRoot(trimmed);
            if (!string.IsNullOrEmpty(root)) return BuildDiscUri(false, root);
        }

        if (Directory.Exists(trimmed))
        {
            var root = Path.GetPathRoot(trimmed);
            if (!string.IsNullOrEmpty(root))
            {
                try
                {
                    var drive = new DriveInfo(root);
                    if (drive.DriveType == DriveType.CDRom && drive.IsReady)
                    {
                        var kind = IsBluRay(drive) ? DiscKind.BluRay : IsDvd(drive) ? DiscKind.Dvd : DiscKind.AudioCd;
                        return BuildDiscUri(kind, drive.Name);
                    }
                }
                catch { }
            }
        }

        return MediaFormats.IsSupported(trimmed) ? trimmed : null;
    }

    internal static void RegisterWindowsShellVerbs()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            RegisterVerb("AudioCD", "PlayWithRise", "Play with Rise Media Player", $"\"{exe}\" \"cdda://?device=%1\"", exe);
            RegisterVerb("DVD", "PlayWithRise", "Play with Rise Media Player", $"\"{exe}\" \"dvd://?device=%1\"", exe);
            RegisterVerb("BluRay", "PlayWithRise", "Play with Rise Media Player", $"\"{exe}\" \"bd://?device=%1\"", exe);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Unable to register CD/DVD shell verbs: {ex.Message}");
        }
    }

    private static void RegisterVerb(string progId, string verb, string displayName, string command, string iconPath)
    {
        using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{progId}\shell\{verb}");
        if (key == null) return;
        key.SetValue("", displayName);
        key.SetValue("Icon", $"\"{iconPath}\",0");
        using var cmd = key.CreateSubKey("command");
        cmd?.SetValue("", command);
    }
}
