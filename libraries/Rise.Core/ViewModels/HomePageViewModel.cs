using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.Mvvm.Messaging.Messages;
using Microsoft.UI.Dispatching;
using Screenbox.Core.Contexts;
using Screenbox.Core.Coordinators;
using Screenbox.Core.Helpers;
using Screenbox.Core.Messages;
using Screenbox.Core.Models;
using Screenbox.Core.Services;

namespace Screenbox.Core.ViewModels;

/// <summary>
/// Home page view model. Shows a landing page with recently added albums and videos.
/// </summary>
public sealed partial class HomePageViewModel : ObservableRecipient,
    IRecipient<PropertyChangedMessage<MusicLibrary>>,
    IRecipient<PropertyChangedMessage<VideosLibrary>>
{
    private const int MaxRecentItems = 12;

    public ObservableCollection<AlbumViewModel> RecentAlbums { get; } = [];

    public ObservableCollection<MediaViewModel> RecentVideos { get; } = [];

    [ObservableProperty] public partial AlbumViewModel? ContextAlbum { get; set; }
    [ObservableProperty] public partial MediaViewModel? ContextVideo { get; set; }
    [ObservableProperty] public partial bool HasContent { get; set; }

    private readonly LibraryContext _libraryContext;
    private readonly INavigationService _navigationService;
    private readonly ILibraryCoordinator _libraryCoordinator;
    private readonly IFilesService _filesService;
    private readonly LibrarySettingsContext _librarySettings;
    private readonly DispatcherQueue _dispatcherQueue;

    public HomePageViewModel(
        LibraryContext libraryContext,
        INavigationService navigationService,
        ILibraryCoordinator libraryCoordinator,
        IFilesService filesService,
        LibrarySettingsContext librarySettings)
    {
        _libraryContext = libraryContext;
        _navigationService = navigationService;
        _libraryCoordinator = libraryCoordinator;
        _filesService = filesService;
        _librarySettings = librarySettings;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

        Messenger.Register<PropertyChangedMessage<MusicLibrary>>(this);
        Messenger.Register<PropertyChangedMessage<VideosLibrary>>(this);
    }

    public void Receive(PropertyChangedMessage<MusicLibrary> message)
    {
        _dispatcherQueue.TryEnqueue(UpdateRecentItems);
    }

    public void Receive(PropertyChangedMessage<VideosLibrary> message)
    {
        _dispatcherQueue.TryEnqueue(UpdateRecentItems);
    }

    public void OnLoaded()
    {
        UpdateRecentItems();
    }

    private void UpdateRecentItems()
    {
        RecentAlbums.SyncItems(_libraryContext.Music.Albums.Values
            .Where(album => album.HasSongs)
            .OrderByDescending(album => album.DateAdded)
            .ThenBy(album => album.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(MaxRecentItems)
            .ToList());

        RecentVideos.SyncItems(_libraryContext.Videos.Videos
            .OrderByDescending(video => video.DateAdded)
            .ThenBy(video => video.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(MaxRecentItems)
            .ToList());

        HasContent = RecentAlbums.Count > 0 || RecentVideos.Count > 0;
    }

    [RelayCommand]
    private void OpenAlbum(AlbumViewModel? album)
    {
        if (album is null) return;
        _navigationService.Navigate(typeof(AlbumDetailsPageViewModel),
            new NavigationMetadata(typeof(HomePageViewModel), album));
    }

    [RelayCommand]
    private void OpenVideo(MediaViewModel? video)
    {
        if (video is null) return;
        _navigationService.Navigate(typeof(VideosPageViewModel));
    }

    [RelayCommand]
    private void OpenFolder(AlbumViewModel? album)
    {
        if (album?.RelatedSongs.FirstOrDefault() is { } song)
        {
            _filesService.OpenFileLocationAsync(song.Location);
        }
    }

    [RelayCommand]
    private async System.Threading.Tasks.Task AddMusicFolderAsync()
    {
        string? path = await _filesService.PickFolderAsync();
        if (path is null) return;
        _librarySettings.AddMusicFolder(path);
        await _libraryCoordinator.RefreshWatchersAsync();
        await _libraryCoordinator.FetchMusicAsync(false);
    }
}
