using System.Collections.Generic;
using System.IO;

namespace Rise.App.Player;

internal static class DiscHelper
{
    internal static IReadOnlyList<DriveInfo> GetOpticalDrives() => DiscUri.GetOpticalDrives();

    internal static DriveInfo? FindReadyDrive(bool dvd) => DiscUri.FindReadyDrive(dvd);

    internal static string BuildDiscUri(bool dvd, string driveName) => DiscUri.BuildDiscUri(dvd, driveName);

    internal static (string MpvUrl, string? Device) ParseDiscUri(string uri) => DiscUri.ParseDiscUri(uri);

    internal static string? TryResolveActivationTarget(string arg) => PlaybackActivation.TryResolveActivationTarget(arg);
}
