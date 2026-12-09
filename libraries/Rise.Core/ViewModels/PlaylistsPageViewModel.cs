using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.DependencyInjection;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Screenbox.Core.Contexts;
using Screenbox.Core.Enums;
using Screenbox.Core.Messages;
using Screenbox.Core.Services;

namespace Screenbox.Core.ViewModels;

public partial class PlaylistsPageViewModel : ObservableRecipient
{
    public SelectionViewModel Selection { get; }

    [ObservableProperty]
    public partial PlaylistViewModel? ContextPlaylist { get; set; }

    [ObservableProperty] public partial PlaylistViewModel? SelectedPlaylist { get; set; }

    private readonly IFilesService _filesService;
    private readonly IPlaylistService _playlistService;
    private readonly PlaylistsContext _playlistsContext;

    public ObservableCollection<PlaylistViewModel> Playlists => _playlistsContext.Playlists;

    public PlaylistsPageViewModel(IFilesService filesService, IPlaylistService playlistService,
        PlaylistsContext playlistsContext, SelectionViewModel selection)
    {
        Selection = selection;
        _filesService = filesService;
        _playlistService = playlistService;
        _playlistsContext = playlistsContext;

        Selection.SetItemsSource(Playlists);
        ((INotifyCollectionChanged)Selection.SelectedRanges).CollectionChanged += Selection_SelectedRangesChanged;
    }

    private void Selection_SelectedRangesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        DeleteSelectedCommand.NotifyCanExecuteChanged();
    }

    public async Task CreatePlaylistAsync(string displayName)
    {
        var playlist = Ioc.Default.GetRequiredService<PlaylistViewModel>();
        playlist.Name = displayName;
        await playlist.SaveAsync();

        Playlists.Insert(0, playlist);
        Messenger.Send(new NotificationMessage(NotificationLevel.Success, NotificationKind.PlaylistCreated, title: displayName));
    }

    public async Task RenamePlaylistAsync(PlaylistViewModel playlist, string newDisplayName)
    {
        await playlist.RenameAsync(newDisplayName);
        Messenger.Send(new NotificationMessage(NotificationLevel.Success, NotificationKind.PlaylistRenamed, title: newDisplayName));
    }

    public async Task DeletePlaylistAsync(PlaylistViewModel playlist)
    {
        string playlistName = playlist.Name;
        await _playlistService.DeletePlaylistAsync(playlist.Id);
        Playlists.Remove(playlist);
        Messenger.Send(new NotificationMessage(NotificationLevel.Success, NotificationKind.PlaylistDeleted, title: playlistName));
    }

    [RelayCommand]
    private async Task ImportPlaylistAsync()
    {
        string? filePath = await _filesService.PickFileAsync(".m3u8", ".m3u");
        if (filePath is null) return;

        IReadOnlyList<MediaViewModel> items = await _playlistService.ImportPlaylistItemsAsync(filePath);
        if (items.Count == 0) return;

        var playlist = Ioc.Default.GetRequiredService<PlaylistViewModel>();
        playlist.Name = System.IO.Path.GetFileNameWithoutExtension(filePath);
        await playlist.AddItemsAsync(items);
        Playlists.Insert(0, playlist);
        Messenger.Send(new NotificationMessage(NotificationLevel.Success, NotificationKind.PlaylistCreated, title: playlist.Name));
    }

    public async Task ExportPlaylistAsync(PlaylistViewModel playlist)
    {
        string? filePath = await _filesService.PickSaveFileAsync(playlist.Name, ".m3u8");
        if (filePath is null) return;

        await _playlistService.ExportPlaylistItemsAsync(playlist.Items.Select(item => item.Media).ToList(), filePath);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task DeleteSelectedAsync()
    {
        var selectedItems = Selection.GetSelectedItems<PlaylistViewModel>();
        foreach (PlaylistViewModel item in selectedItems)
        {
            await DeletePlaylistAsync(item);
        }

        Selection.DisableSelectionMode();
    }

    private bool HasSelection => Selection.SelectedRanges.Count > 0;
}
