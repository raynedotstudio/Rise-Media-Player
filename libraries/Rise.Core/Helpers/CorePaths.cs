using System;
using System.IO;

namespace Screenbox.Core.Helpers;

/// <summary>
/// Provides the application's data locations. The app is unpackaged, so all state lives under
/// <c>%LOCALAPPDATA%\Screenbox</c> instead of the UWP application data virtualized folders.
/// </summary>
public static class CorePaths
{
    public static string AppDataFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Screenbox");

    public static string DatabaseFile => Path.Combine(AppDataFolder, "screenbox.db");

    public static string SettingsFile => Path.Combine(AppDataFolder, "settings.json");

    public static string ArtworkCacheFolder => Path.Combine(AppDataFolder, "ArtworkCache");

    public static string PlaylistThumbnailFolder => Path.Combine(AppDataFolder, "PlaylistThumbnails");

    public static string DefaultMusicFolder => Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);

    public static string DefaultVideosFolder => Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(AppDataFolder);
    }
}
