using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Screenbox.Core.Enums;
using Screenbox.Core.Factories;
using Screenbox.Core.Messages;
using Screenbox.Core.Models;
using Screenbox.Core.Services;

namespace Screenbox.Core.ViewModels;

public sealed partial class PlaylistDetailsPageViewModel : ObservableRecipient
{
    [ObservableProperty]
    public partial PlaylistViewModel? Source { get; set; }

    [ObservableProperty]
    public partial PlaylistItemViewModel? ContextItem { get; set; }

    [ObservableProperty]
    public partial PlaylistItemViewModel? FirstItem { get; set; }

    private readonly IFilesService _filesService;
    private readonly ISourceMetadataService _sourceMetadataService;
    private readonly IPlaylistService _playlistService;
    private readonly MediaViewModelFactory _mediaFactory;

    public PlaylistDetailsPageViewModel(
        IFilesService filesService,
        ISourceMetadataService sourceMetadataService,
        IPlaylistService playlistService,
        MediaViewModelFactory mediaFactory)
    {
        _filesService = filesService;
        _sourceMetadataService = sourceMetadataService;
        _playlistService = playlistService;
        _mediaFactory = mediaFactory;
    }

    public void OnNavigatedTo(object? parameter)
    {
        if (Source is not null)
        {
            Source.Items.CollectionChanged -= SourceItems_CollectionChanged;
        }

        Source = parameter switch
        {
            NavigationMetadata { Parameter: PlaylistViewModel source } => source,
            PlaylistViewModel source => source,
            _ => throw new ArgumentException("Navigation parameter is not a playlist")
        };

        if (Source is not null)
        {
            Source.Items.CollectionChanged += SourceItems_CollectionChanged;
            _ = Source.LoadThumbnailAsync();
        }

        FirstItem = Source?.Items.FirstOrDefault();
    }

    private void SourceItems_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        FirstItem = Source?.Items.FirstOrDefault();
    }

    [RelayCommand]
    private async Task Remove(PlaylistItemViewModel? item)
    {
        if (Source is null || item is null) return;
        Source.Items.Remove(item);
        await Source.SaveAsync();
    }

    [RelayCommand]
    private async Task AddFilesAsync()
    {
        if (Source == null) return;

        IReadOnlyList<string> files = await _filesService.PickMultipleFilesAsync();
        if (files.Count == 0) return;

        var items = files.Where(Screenbox.Core.Helpers.FilesHelpers.IsSupportedFile)
            .Select(_mediaFactory.GetOrCreate)
            .ToList();
        if (items.Count == 0) return;

        await Task.WhenAll(items.Select(m => m.LoadDetailsAsync(_sourceMetadataService)));
        await Source.AddItemsAsync(items);
    }

    public async Task ExportPlaylistAsync()
    {
        if (Source == null) return;

        string? filePath = await _filesService.PickSaveFileAsync(Source.Name, ".m3u8");
        if (filePath is null) return;

        await _playlistService.ExportPlaylistItemsAsync(Source.Items.Select(item => item.Media).ToList(), filePath);
    }

    public async Task<bool> DeletePlaylistAsync()
    {
        if (Source == null) return false;

        string playlistName = Source.Name;
        await _playlistService.DeletePlaylistAsync(Source.Id);
        Messenger.Send(new NotificationMessage(NotificationLevel.Success, NotificationKind.PlaylistDeleted, title: playlistName));
        return true;
    }

    public async Task RenamePlaylistAsync(string newDisplayName)
    {
        if (Source == null) return;
        await Source.RenameAsync(newDisplayName);
        Messenger.Send(new NotificationMessage(NotificationLevel.Success, NotificationKind.PlaylistRenamed, title: newDisplayName));
    }
}
