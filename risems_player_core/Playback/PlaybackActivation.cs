using System;
using System.IO;

namespace Rise.App.Player;

internal static class PlaybackActivation
{
    internal static string? TryResolveActivationTarget(string arg)
    {
        if (string.IsNullOrWhiteSpace(arg)) return null;
        var trimmed = arg.Trim().Trim('"');
        if (MediaSource.IsDisc(trimmed) || MediaSource.IsStream(trimmed)) return trimmed;

        if (trimmed.EndsWith(".cda", StringComparison.OrdinalIgnoreCase))
        {
            var root = Path.GetPathRoot(trimmed);
            if (!string.IsNullOrEmpty(root)) return DiscUri.BuildDiscUri(false, root);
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
                        var isDvd = Directory.Exists(Path.Combine(drive.RootDirectory.FullName, "VIDEO_TS"));
                        return DiscUri.BuildDiscUri(isDvd, drive.Name);
                    }
                }
                catch { }
            }
        }

        return MediaFormats.IsSupported(trimmed) ? trimmed : null;
    }
}
