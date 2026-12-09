using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.DependencyInjection;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.Mvvm.Messaging.Messages;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml.Controls;
using Screenbox.Core.Contexts;
using Screenbox.Core.Coordinators;
using Screenbox.Core.Enums;
using Screenbox.Core.Helpers;
using Screenbox.Core.Messages;
using Screenbox.Core.Models;
using Screenbox.Core.Services;

namespace Screenbox.Core.ViewModels;

public sealed partial class MainPageViewModel : ObservableRecipient,
    IRecipient<NavigationViewDisplayModeRequestMessage>,
    IRecipient<CriticalErrorMessage>
{
    [ObservableProperty] public partial bool IsPaneOpen { get; set; }
    [ObservableProperty] public partial string SearchQuery { get; set; }
    [ObservableProperty] public partial string CriticalErrorMessage { get; set; }
    [ObservableProperty] public partial bool HasCriticalError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial NavigationViewDisplayMode NavigationViewDisplayMode { get; set; }

    private readonly ISearchService _searchService;
    private readonly INavigationService _navigationService;
    private readonly ILibraryCoordinator _libraryCoordinator;
    private readonly PlaylistsContext _playlistsContext;
    private readonly IPlaylistService _playlistService;
    private readonly ILogger<MainPageViewModel> _logger;

    /// <summary>
    /// Gets the collection of search suggestions for the current search query.
    /// </summary>
    public ObservableCollection<SearchSuggestion> SearchSuggestions { get; }

    public MainPageViewModel(ISearchService searchService, INavigationService navigationService,
        ILibraryCoordinator libraryCoordinator, PlaylistsContext playlistsContext,
        IPlaylistService playlistService, ILogger<MainPageViewModel> logger)
    {
        _searchService = searchService;
        _navigationService = navigationService;
        _libraryCoordinator = libraryCoordinator;
        _playlistsContext = playlistsContext;
        _playlistService = playlistService;
        _logger = logger;
        SearchQuery = string.Empty;
        CriticalErrorMessage = string.Empty;
        SearchSuggestions = new ObservableCollection<SearchSuggestion>();

        Messenger.Register<NavigationViewDisplayModeRequestMessage>(this);
        Messenger.Register<CriticalErrorMessage>(this);
    }

    public void Receive(CriticalErrorMessage message)
    {
        HasCriticalError = true;
        CriticalErrorMessage = message.Message;
    }

    public void Receive(NavigationViewDisplayModeRequestMessage message)
    {
        message.Reply(NavigationViewDisplayMode);
    }

    public bool TryGetPageTypeFromParameter(object? parameter, out Type pageType)
    {
        pageType = typeof(object);
        return parameter is NavigationMetadata metadata &&
               _navigationService.TryGetPageType(metadata.RootViewModelType, out pageType);
    }

    /// <summary>
    /// Updates the <see cref="SearchSuggestions"/> collection based on the specified search query text.
    /// </summary>
    public void UpdateSearchSuggestions(string text)
    {
        IReadOnlyList<SearchSuggestion> suggestions = _searchService.GetSuggestions(text);

        for (int i = 0; i < suggestions.Count; i++)
        {
            SearchSuggestion newItem = suggestions[i];
            if (i < SearchSuggestions.Count)
            {
                SearchSuggestion oldItem = SearchSuggestions[i];
                if (!Equals(oldItem, newItem))
                {
                    SearchSuggestions[i] = newItem;
                }
            }
            else
            {
                SearchSuggestions.Add(newItem);
            }
        }

        for (int i = SearchSuggestions.Count - 1; i >= suggestions.Count; i--)
        {
            SearchSuggestions.RemoveAt(i);
        }
    }

    public void ClearSearchSuggestions()
    {
        SearchSuggestions.Clear();
    }

    public void SubmitSearch(string queryText)
    {
        string searchQuery = queryText.Trim();
        if (searchQuery.Length > 0)
        {
            SearchResult result = _searchService.SearchLocalLibrary(searchQuery);
            _navigationService.Navigate(typeof(SearchResultPageViewModel), result);
        }
    }

    public void SelectSuggestion(SearchSuggestion chosenSuggestion)
    {
        if (chosenSuggestion.Data is null) return;

        switch (chosenSuggestion.Data)
        {
            case AlbumViewModel album:
                _navigationService.Navigate(typeof(AlbumDetailsPageViewModel), album);
                break;
            case ArtistViewModel artist:
                _navigationService.Navigate(typeof(ArtistDetailsPageViewModel), artist);
                break;
            case PlaylistViewModel playlist:
                _navigationService.Navigate(typeof(PlaylistDetailsPageViewModel), playlist);
                break;
            case MediaViewModel { Album: { } album }:
                _navigationService.Navigate(typeof(AlbumDetailsPageViewModel), album);
                break;
            case MediaViewModel:
                _navigationService.Navigate(typeof(AllVideosPageViewModel));
                break;
        }
    }

    public async Task FetchLibraries()
    {
        try
        {
            await _libraryCoordinator.EnsureWatchingAsync();
        }
        catch (Exception)
        {
            // pass
        }

        try
        {
            await Task.WhenAll(
                FetchMusicLibraryAsync(),
                FetchVideosLibraryAsync(),
                FetchPlaylistsAsync());

            await FetchPlaylistsAsync();
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to fetch startup libraries.");
        }
    }

    private async Task FetchMusicLibraryAsync()
    {
        try
        {
            await _libraryCoordinator.FetchMusicAsync();
        }
        catch (UnauthorizedAccessException)
        {
            Messenger.Send(new NotificationMessage(NotificationLevel.Error, NotificationKind.MusicLibraryAccessDenied));
        }
        catch (Exception e)
        {
            Messenger.Send(new NotificationMessage(NotificationLevel.Error, NotificationKind.None, message: e.Message));
            _logger.LogError(e, "Failed to fetch the music library.");
        }
    }

    private async Task FetchVideosLibraryAsync()
    {
        try
        {
            await _libraryCoordinator.FetchVideosAsync();
        }
        catch (UnauthorizedAccessException)
        {
            Messenger.Send(new NotificationMessage(NotificationLevel.Error, NotificationKind.VideosLibraryAccessDenied));
        }
        catch (Exception e)
        {
            Messenger.Send(new NotificationMessage(NotificationLevel.Error, NotificationKind.None, message: e.Message));
            _logger.LogError(e, "Failed to fetch the videos library.");
        }
    }

    private async Task FetchPlaylistsAsync()
    {
        try
        {
            var loaded = await _playlistService.ListPlaylistsAsync();
            _playlistsContext.Playlists.Clear();
            foreach (var p in loaded)
            {
                var playlist = Ioc.Default.GetRequiredService<PlaylistViewModel>();
                try
                {
                    playlist.Load(p);
                    _playlistsContext.Playlists.Add(playlist);
                }
                catch (Exception e)
                {
                    _logger.LogError(e, "Failed to load playlist '{PlaylistId}'.", p.Id);
                }
            }
        }
        catch (Exception e)
        {
            Messenger.Send(new NotificationMessage(NotificationLevel.Error, NotificationKind.None, message: e.Message));
            _logger.LogError(e, "Failed to fetch playlists.");
        }
    }
}
