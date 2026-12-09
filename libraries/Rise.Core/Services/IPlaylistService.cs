using System.Collections.Generic;
using System.Threading.Tasks;
using Screenbox.Core.Models;
using Screenbox.Core.ViewModels;

namespace Screenbox.Core.Services;

/// <summary>
/// Stateless service for user playlist persistence and export/import operations.
/// </summary>
public interface IPlaylistService
{
    Task SavePlaylistAsync(PlaylistRecordDto playlist);

    Task<PlaylistRecordDto?> LoadPlaylistAsync(string id);

    Task<IReadOnlyList<PlaylistRecordDto>> ListPlaylistsAsync();

    Task DeletePlaylistAsync(string id);

    Task AddToPlaylistAsync(string playlistId, IReadOnlyList<MediaViewModel> items);

    /// <summary>
    /// Imports playlist entries from an M3U/M3U8 file path.
    /// </summary>
    Task<IReadOnlyList<MediaViewModel>> ImportPlaylistItemsAsync(string filePath);

    /// <summary>
    /// Exports playlist entries to a UTF-8 M3U8 file path.
    /// </summary>
    Task ExportPlaylistItemsAsync(IReadOnlyList<MediaViewModel> items, string filePath);
}
