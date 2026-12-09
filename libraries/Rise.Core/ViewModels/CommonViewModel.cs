using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.Mvvm.Messaging.Messages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Screenbox.Core.MediaSources;
using Screenbox.Core.Messages;
using Screenbox.Core.Services;

namespace Screenbox.Core.ViewModels;

public sealed partial class CommonViewModel : ObservableRecipient,
    IRecipient<PropertyChangedMessage<NavigationViewDisplayMode>>
{
    public Dictionary<Type, string> NavigationStates { get; }

    [ObservableProperty] public partial NavigationViewDisplayMode NavigationViewDisplayMode { get; set; }
    [ObservableProperty] public partial Thickness ScrollBarMargin { get; set; }
    [ObservableProperty] public partial Thickness FooterBottomPaddingMargin { get; set; }
    [ObservableProperty] public partial double FooterBottomPaddingHeight { get; set; }

    private readonly INavigationService _navigationService;
    private readonly IMediaPlayerLauncher _mediaPlayerLauncher;
    private readonly Dictionary<string, object> _pageStates;

    public CommonViewModel(INavigationService navigationService, IMediaPlayerLauncher mediaPlayerLauncher)
    {
        _navigationService = navigationService;
        _mediaPlayerLauncher = mediaPlayerLauncher;
        NavigationViewDisplayMode = Messenger.Send<NavigationViewDisplayModeRequestMessage>();
        NavigationStates = new Dictionary<Type, string>();
        _pageStates = new Dictionary<string, object>();

        ScrollBarMargin = (Thickness)Application.Current.Resources["ContentPageScrollBarMargin"];
        FooterBottomPaddingMargin = (Thickness)Application.Current.Resources["ContentPageBottomMargin"];
        FooterBottomPaddingHeight = (double)Application.Current.Resources["ContentPageBottomPaddingHeight"];

        Messenger.Register<PropertyChangedMessage<NavigationViewDisplayMode>>(this);
    }

    public void Receive(PropertyChangedMessage<NavigationViewDisplayMode> message)
    {
        NavigationViewDisplayMode = message.NewValue;
    }

    public void SavePageState(object state, string pageTypeName, int backStackDepth)
    {
        _pageStates[pageTypeName + backStackDepth] = state;
    }

    public bool TryGetPageState(string pageTypeName, int backStackDepth, out object? state)
    {
        return _pageStates.TryGetValue(pageTypeName + backStackDepth, out state);
    }

    [RelayCommand]
    private void PlayMedia(object? item)
    {
        IEnumerable<MediaViewModel> medias = item switch
        {
            MediaViewModel media => [media],
            StorageItemViewModel { Media: { } media } => [media],
            AlbumViewModel album => album.OrderedSongs,
            ArtistViewModel artist => artist.OrderedSongs,
            PlaylistViewModel playlist => playlist.Items.Select(i => i.Media),
            IEnumerable<MediaViewModel> list => list,
            _ => [],
        };

        IEnumerable<string> paths = medias
            .Select(m => m.Source as IFileMediaSource)
            .Where(source => source is not null)
            .Select(source => source!.Path);
        _mediaPlayerLauncher.Open(paths);
    }

    [RelayCommand]
    private void OpenAlbum(AlbumViewModel? album)
    {
        if (album == null) return;
        _navigationService.Navigate(typeof(AlbumDetailsPageViewModel),
            new NavigationMetadata(typeof(MusicPageViewModel), album));
    }

    [RelayCommand]
    private void OpenArtist(ArtistViewModel? artist)
    {
        if (artist == null) return;
        _navigationService.Navigate(typeof(ArtistDetailsPageViewModel),
            new NavigationMetadata(typeof(MusicPageViewModel), artist));
    }

    [RelayCommand]
    private void OpenPlaylist(PlaylistViewModel? playlist)
    {
        if (playlist == null) return;
        _navigationService.Navigate(typeof(PlaylistDetailsPageViewModel),
            new NavigationMetadata(typeof(PlaylistsPageViewModel), playlist));
    }
}
