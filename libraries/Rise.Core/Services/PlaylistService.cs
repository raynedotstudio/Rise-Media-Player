using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Screenbox.Core.Factories;
using Screenbox.Core.Helpers;
using Screenbox.Core.MediaSources;
using Screenbox.Core.Models;
using Screenbox.Core.ViewModels;
using MediaPlaybackType = Screenbox.Core.Enums.MediaPlaybackType;

namespace Screenbox.Core.Services;

public sealed class PlaylistService : IPlaylistService
{
    private readonly IDatabaseService _databaseService;
    private readonly MediaViewModelFactory _mediaFactory;

    public PlaylistService(
        IDatabaseService databaseService,
        MediaViewModelFactory mediaFactory)
    {
        _databaseService = databaseService;
        _mediaFactory = mediaFactory;
    }

    public async Task SavePlaylistAsync(PlaylistRecordDto playlist)
    {
        await _databaseService.SavePlaylistAsync(playlist);
    }

    public async Task<PlaylistRecordDto?> LoadPlaylistAsync(string id)
    {
        return await _databaseService.LoadPlaylistAsync(id);
    }

    public async Task<IReadOnlyList<PlaylistRecordDto>> ListPlaylistsAsync()
    {
        return await _databaseService.ListPlaylistsAsync();
    }

    public async Task DeletePlaylistAsync(string id)
    {
        await _databaseService.DeletePlaylistAsync(id);
    }

    public async Task AddToPlaylistAsync(string playlistId, IReadOnlyList<MediaViewModel> items)
    {
        if (string.IsNullOrWhiteSpace(playlistId)) throw new ArgumentException("Value cannot be null or whitespace.", nameof(playlistId));
        if (items is null) throw new ArgumentNullException(nameof(items));
        if (items.Count == 0) return;

        PlaylistRecordDto? playlist = await LoadPlaylistAsync(playlistId);
        if (playlist is null)
        {
            throw new InvalidOperationException($"Playlist '{playlistId}' was not found.");
        }

        foreach (MediaViewModel m in items)
        {
            if (m is null) continue;
            playlist.Items.Add(RawMediaRecordDto.FromMediaViewModel(m));
        }

        playlist.LastUpdated = DateTimeOffset.Now;
        await SavePlaylistAsync(playlist);
    }

    public Task<IReadOnlyList<MediaViewModel>> ImportPlaylistItemsAsync(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return Task.FromResult<IReadOnlyList<MediaViewModel>>(Array.Empty<MediaViewModel>());
        }

        string playlistDirectory = Path.GetDirectoryName(filePath) ?? string.Empty;
        var items = new List<MediaViewModel>();

        foreach (string rawLine in File.ReadLines(filePath))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;

            string path = line;
            if (Uri.TryCreate(line, UriKind.Absolute, out Uri? uri) && uri.IsFile)
            {
                path = uri.LocalPath;
            }
            else if (!Path.IsPathRooted(line))
            {
                path = Path.Combine(playlistDirectory, line);
            }

            if (!FilesHelpers.IsSupportedFile(path)) continue;

            items.Add(_mediaFactory.GetOrCreate(Path.GetFullPath(path)));
        }

        return Task.FromResult<IReadOnlyList<MediaViewModel>>(items);
    }

    public async Task ExportPlaylistItemsAsync(IReadOnlyList<MediaViewModel> items, string filePath)
    {
        var sb = new StringBuilder();
        sb.AppendLine("#EXTM3U");

        foreach (MediaViewModel item in items)
        {
            if (string.IsNullOrWhiteSpace(item.Location) || string.Equals(item.Location, "about:blank", StringComparison.Ordinal))
                continue;

            int durationSeconds = item.Duration > TimeSpan.Zero
                ? (int)Math.Round(item.Duration.TotalSeconds)
                : -1;

            string title = item.Name;
            string path = Uri.TryCreate(item.Location, UriKind.Absolute, out var uri)
                ? uri.AbsoluteUri
                : item.Location;

            sb.AppendLine($"#EXTINF:{durationSeconds},{title}")
              .AppendLine(path);
        }

        await File.WriteAllTextAsync(filePath, sb.ToString(), Encoding.UTF8);
    }
}
