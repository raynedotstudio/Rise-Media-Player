using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Specialized;
using System.Threading.Tasks;
using System.Windows.Input;
using Rise.App.Player.Services;

namespace Rise.App.Player;

public sealed partial class SettingsLibraryPage : UserControl
{
    private bool initializing;

    private PlayerViewModel viewModel = null!;

    public SettingsLibraryPage()
    {
        InitializeComponent();
    }

    public PlayerViewModel ViewModel
    {
        get => viewModel;
        set
        {
            viewModel = value;
            BuildLocationRows();
        }
    }

    internal SettingsViewModel Settings { get; set; } = null!;

    internal IPlayerSettings Preferences { get; set; } = null!;

    internal void SetInitializing(bool value) => initializing = value;

    // One row per music or video folder, each with its own remove button. Rebuilt when either list changes.
    private void BuildLocationRows()
    {
        if (viewModel is null) return;
        viewModel.MusicLibraryFolders.CollectionChanged -= OnLocationsChanged;
        viewModel.VideoLibraryFolders.CollectionChanged -= OnLocationsChanged;
        viewModel.MusicLibraryFolders.CollectionChanged += OnLocationsChanged;
        viewModel.VideoLibraryFolders.CollectionChanged += OnLocationsChanged;
        RebuildLocationRows();
    }

    private void OnLocationsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RebuildLocationRows();
        LibraryLocationsExpander.Description = viewModel.LibrarySummary;
    }

    private void RebuildLocationRows()
    {
        var items = LibraryLocationsExpander.Items;
        items.Clear();
        foreach (var folder in viewModel.MusicLibraryFolders) items.Add(CreateLocationRow(folder, viewModel.RemoveMusicFolderCommand));
        foreach (var folder in viewModel.VideoLibraryFolders) items.Add(CreateLocationRow(folder, viewModel.RemoveVideoFolderCommand));
        }

    private static SettingsCard CreateLocationRow(string folder, ICommand command)
    {
        var remove = new Button
        {
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            Content = new FontIcon { Glyph = "\uE711" },
            Command = command,
            CommandParameter = folder,
        };
        ToolTipService.SetToolTip(remove, "Remove folder");
        return new SettingsCard
        {
            Header = LibraryFolderHelper.GetFolderName(folder),
            Description = folder,
            Content = remove,
        };
    }

    internal void SyncFromState()
    {
        initializing = true;
        try
        {
            LibraryLocationsExpander.Description = ViewModel.LibrarySummary;
            AmmSection.Visibility = ShellContextMenuRegistrar.IsAmmInstalled() ? Visibility.Visible : Visibility.Collapsed;
            var (ammMenu, ammProps, ammConvert) = Preferences.AmmContextMenu;
            AmmShowMenuToggle.IsOn = ammMenu;
            AmmShowPropertiesToggle.IsOn = ammProps;
            AmmShowConvertToggle.IsOn = ammConvert;
            AmmShowPropertiesToggle.IsEnabled = ammMenu;
            AmmShowConvertToggle.IsEnabled = ammMenu;
            ShowRecentToggle.IsOn = Preferences.ShowRecentMedia;
            PositionHistoryToggle.IsOn = Preferences.PlaybackPositionHistory;
            AutoResumeToggle.IsOn = ResumeStore.AutoResume;
            AutoResumeToggle.IsEnabled = PositionHistoryToggle.IsOn;
            InternetArtistArtToggle.IsOn = Preferences.InternetArtistArt;
            CacheArtistArtToggle.IsOn = Preferences.CacheArtistArt;
            AnimatedArtToggle.IsOn = Preferences.AnimatedArt;
            CacheAlbumArtToggle.IsOn = Preferences.CacheAlbumArt;
            CacheVideoThumbnailsToggle.IsOn = Preferences.CacheVideoThumbnails;
            ArtistInfoToggle.IsOn = Preferences.ArtistInfo;
            SimilarArtistsToggle.IsOn = Preferences.SimilarArtists;
            var ytDlpInstalled = YtDlp.IsInstalled();
            ArtistMusicVideosToggle.IsEnabled = ytDlpInstalled;
            ArtistMusicVideosToggle.IsOn = ytDlpInstalled && Preferences.ArtistMusicVideos;
            ArtistMusicVideosNote.Visibility = ytDlpInstalled ? Visibility.Collapsed : Visibility.Visible;
        }
        finally
        {
            initializing = false;
        }
    }

    private void OnShowRecentToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        Preferences.ShowRecentMedia = ShowRecentToggle.IsOn;
        ViewModel.RefreshRecentlyPlayed();
    }

    private void OnClearRecentMediaClick(object sender, RoutedEventArgs e)
    {
        ViewModel.ClearRecentlyPlayed();
    }

    private void OnPositionHistoryToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        Preferences.PlaybackPositionHistory = PositionHistoryToggle.IsOn;
        AutoResumeToggle.IsEnabled = PositionHistoryToggle.IsOn;
    }

    private void OnAutoResumeToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        ResumeStore.SetAutoResume(AutoResumeToggle.IsOn);
    }

    private void OnClearPositionHistoryClick(object sender, RoutedEventArgs e)
    {
        ResumeStore.ClearAll();
    }

    private void OnInternetArtistArtToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        Preferences.InternetArtistArt = InternetArtistArtToggle.IsOn;
    }

    private void OnArtistInfoToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        Preferences.ArtistInfo = ArtistInfoToggle.IsOn;
    }

    private void OnSimilarArtistsToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        Preferences.SimilarArtists = SimilarArtistsToggle.IsOn;
    }

    private void OnArtistMusicVideosToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        Preferences.ArtistMusicVideos = ArtistMusicVideosToggle.IsOn;
    }

    private void OnCacheArtistArtToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        Preferences.CacheArtistArt = CacheArtistArtToggle.IsOn;
    }

    private void OnAnimatedArtToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        Preferences.AnimatedArt = AnimatedArtToggle.IsOn;
    }

    private void OnClearArtistArtCacheClick(object sender, RoutedEventArgs e)
    {
        ArtworkCache.ClearArtists();
        ArtistCardArtwork.ClearMemory();
        Preferences.NotifyInternetArtistArtChanged();
    }

    private void OnCacheAlbumArtToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        Preferences.CacheAlbumArt = CacheAlbumArtToggle.IsOn;
    }

    private void OnClearAlbumArtCacheClick(object sender, RoutedEventArgs e)
    {
        ArtworkCache.ClearAlbums();
        AlbumCardArtwork.ClearMemory();
    }

    private void OnCacheVideoThumbnailsToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        Preferences.CacheVideoThumbnails = CacheVideoThumbnailsToggle.IsOn;
    }

    private void OnClearVideoThumbnailsCacheClick(object sender, RoutedEventArgs e)
    {
        ArtworkCache.ClearVideoThumbnails();
        VideoThumbnailArtwork.ClearMemory();
    }

    private void OnAmmContextMenuToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        bool menuOn = AmmShowMenuToggle.IsOn;
        AmmShowPropertiesToggle.IsEnabled = menuOn;
        AmmShowConvertToggle.IsEnabled = menuOn;
        Preferences.SaveAmmContextMenu(
            menuOn,
            AmmShowPropertiesToggle.IsOn,
            AmmShowConvertToggle.IsOn);
        _ = ErrorDialog.Guard(XamlRoot, () => Task.Run(ShellContextMenuRegistrar.Register));
    }
}