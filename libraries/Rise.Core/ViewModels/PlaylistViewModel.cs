using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.WinUI;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Imaging;
using Screenbox.Core.Enums;
using Screenbox.Core.Factories;
using Screenbox.Core.Messages;
using Screenbox.Core.Models;
using Screenbox.Core.Services;

namespace Screenbox.Core.ViewModels;

public sealed partial class PlaylistViewModel : ObservableRecipient
{
    private const int ThumbnailScanCount = 6;

    public ObservableCollection<PlaylistItemViewModel> Items { get; } = new();

    public double ItemsCount => Items.Count;

    [ObservableProperty] public partial string Name { get; set; } = string.Empty;
    [ObservableProperty] public partial BitmapImage? Thumbnail { get; set; }
    [ObservableProperty] public partial DateTimeOffset LastUpdated { get; set; } = DateTimeOffset.Now;

    public string Id => _id.ToString();

    public bool HasItems => Items.Count > 0;

    private Guid _id = Guid.NewGuid();

    private bool _isLoading;

    private readonly IPlaylistService _playlistService;
    private readonly MediaViewModelFactory _mediaFactory;
    private readonly IMediaThumbnailService _thumbnailService;
    private readonly DispatcherQueueTimer _playlistSaveTimer;
    private readonly ILogger<PlaylistViewModel> _logger;

    public PlaylistViewModel(
        IPlaylistService playlistService,
        MediaViewModelFactory mediaFactory,
        IMediaThumbnailService thumbnailService,
        ILogger<PlaylistViewModel> logger)
    {
        _playlistService = playlistService;
        _mediaFactory = mediaFactory;
        _thumbnailService = thumbnailService;
        _logger = logger;
        _playlistSaveTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();

        Items.CollectionChanged += Items_CollectionChanged;
    }

    private void Items_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(ItemsCount));
        OnPropertyChanged(nameof(HasItems));

        if (_isLoading)
            return;

        _playlistSaveTimer.Debounce(async () =>
        {
            try
            {
                await SaveAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to persist playlist '{PlaylistId}'.", Id);
            }
        }, TimeSpan.FromMilliseconds(50));
    }

    /// <summary>
    /// Populates placeholder identity and display metadata without modifying <see cref="Items"/> or triggering persistence.
    /// </summary>
    public void LoadPlaceholder(string id, string displayName)
    {
        if (!Guid.TryParse(id, out _id)) return;
        Name = displayName;
    }

    public void Load(PlaylistRecordDto persistentPlaylist)
    {
        if (!Guid.TryParse(persistentPlaylist.Id, out _id)) return;
        Name = persistentPlaylist.DisplayName;
        LastUpdated = persistentPlaylist.LastUpdated;
        _isLoading = true;
        Items.Clear();

        foreach (RawMediaRecordDto item in persistentPlaylist.Items)
        {
            try
            {
                MediaViewModel media = ToMediaViewModel(item);
                Items.Add(new PlaylistItemViewModel(media));
            }
            catch
            {
                // Skip malformed entries.
            }
        }

        _isLoading = false;
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(ItemsCount));
    }

    /// <summary>
    /// Loads a cover thumbnail from the first item with readable artwork.
    /// </summary>
    public async Task LoadThumbnailAsync()
    {
        if (Thumbnail is not null) return;

        foreach (PlaylistItemViewModel item in Items.Take(ThumbnailScanCount))
        {
            await item.Media.LoadThumbnailAsync(_thumbnailService);
            if (item.Media.Thumbnail is { } thumbnail)
            {
                Thumbnail = thumbnail;
                return;
            }
        }
    }

    public async Task SaveAsync()
    {
        LastUpdated = DateTimeOffset.Now;
        var persistentPlaylist = ToPersistentPlaylist();
        await _playlistService.SavePlaylistAsync(persistentPlaylist);
    }

    public async Task RenameAsync(string newDisplayName)
    {
        Name = newDisplayName;
        await SaveAsync();
    }

    [RelayCommand]
    public Task AddItemsAsync(IReadOnlyList<MediaViewModel> items)
    {
        return AddItemsAtIndexAsync(items);
    }

    public async Task AddItemsAtIndexAsync(IReadOnlyList<MediaViewModel> items, int insertIndex = -1)
    {
        if (items.Count == 0) return;

        foreach (var item in items)
        {
            var entry = new PlaylistItemViewModel(item);
            if (insertIndex < 0 || insertIndex >= Items.Count)
            {
                Items.Add(entry);
            }
            else
            {
                Items.Insert(insertIndex, entry);
                insertIndex++;
            }
        }

        await SaveAsync();
        Messenger.Send(new NotificationMessage(NotificationLevel.Success, NotificationKind.PlaylistItemsAdded, title: Name, numericValue: items.Count));
    }

    private PlaylistRecordDto ToPersistentPlaylist()
    {
        return new PlaylistRecordDto
        {
            Id = _id.ToString(),
            DisplayName = Name,
            LastUpdated = LastUpdated,
            Items = Items.Select(item => RawMediaRecordDto.FromMediaViewModel(item.Media)).ToList()
        };
    }

    private MediaViewModel ToMediaViewModel(RawMediaRecordDto record)
    {
        MediaViewModel media = _mediaFactory.GetOrCreate(record.Path);
        media.IsAvailable = System.IO.File.Exists(record.Path);

        if (!media.DetailsLoaded)
        {
            if (!string.IsNullOrEmpty(record.Title))
                media.Name = record.Title;

            media.MediaInfo = record.ToMediaInfo();

            if (record.DateAdded != default)
            {
                media.DateAdded = record.DateAdded.ToLocalTime();
            }
        }

        return media;
    }
}
