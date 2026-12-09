using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Screenbox.Core.Enums;
using Screenbox.Core.Helpers;
using Screenbox.Core.Services;

namespace Screenbox.Core.Contexts;

/// <summary>
/// Observable state holder for media library folders and collection sorting preferences.
/// </summary>
public sealed partial class LibrarySettingsContext : SettingsContextBase<LibrarySettingsContext>
{
    private const string MusicFoldersKey = "Libraries/MusicFolders";
    private const string VideoFoldersKey = "Libraries/VideoFolders";
    private const string PersistentSongsSortOrderKey = "Values/Songs/SortOrder";
    private const string PersistentAlbumsSortOrderKey = "Values/Albums/SortOrder";

    public IReadOnlyList<string> MusicFolders => GetList(MusicFoldersKey, GetDefaultFolders(CorePaths.DefaultMusicFolder));

    public IReadOnlyList<string> VideoFolders => GetList(VideoFoldersKey, GetDefaultFolders(CorePaths.DefaultVideosFolder));

    public SongSortOrder SongsSortOrder
    {
        get => Get(PersistentSongsSortOrderKey, SongSortOrder.Title);
        set => Set(PersistentSongsSortOrderKey, value);
    }

    public AlbumSortOrder AlbumsSortOrder
    {
        get => Get(PersistentAlbumsSortOrderKey, AlbumSortOrder.Title);
        set => Set(PersistentAlbumsSortOrderKey, value);
    }

    public LibrarySettingsContext(ISettingsStorage storage) : base(storage)
    {
    }

    public void AddMusicFolder(string path) => AddFolder(MusicFoldersKey, nameof(MusicFolders), MusicFolders, path);

    public void RemoveMusicFolder(string path) => RemoveFolder(MusicFoldersKey, nameof(MusicFolders), MusicFolders, path);

    public void AddVideoFolder(string path) => AddFolder(VideoFoldersKey, nameof(VideoFolders), VideoFolders, path);

    public void RemoveVideoFolder(string path) => RemoveFolder(VideoFoldersKey, nameof(VideoFolders), VideoFolders, path);

    private void AddFolder(string key, string propertyName, IReadOnlyList<string> current, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        string normalized = Path.GetFullPath(path);
        if (current.Contains(normalized, StringComparer.OrdinalIgnoreCase)) return;

        List<string> folders = current.ToList();
        folders.Add(normalized);
        SetList(key, folders, propertyName);
    }

    private void RemoveFolder(string key, string propertyName, IReadOnlyList<string> current, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        List<string> folders = current
            .Where(folder => !string.Equals(folder, path, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (folders.Count == current.Count) return;
        SetList(key, folders, propertyName);
    }

    private static List<string> GetDefaultFolders(string folder)
    {
        return string.IsNullOrWhiteSpace(folder) ? new List<string>() : new List<string> { folder };
    }
}
