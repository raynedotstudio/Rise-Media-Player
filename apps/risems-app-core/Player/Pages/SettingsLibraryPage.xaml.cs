using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Threading.Tasks;
using Rise.App.Player.Services;

namespace Rise.App.Player;

public sealed partial class SettingsLibraryPage : UserControl
{
    private bool initializing;

    public SettingsLibraryPage()
    {
        InitializeComponent();
    }

    public PlayerViewModel ViewModel { get; set; } = null!;

    internal SettingsViewModel Settings { get; set; } = null!;

    internal void SetInitializing(bool value) => initializing = value;

    internal void SyncFromState()
    {
        initializing = true;
        try
        {
            AmmSection.Visibility = ShellContextMenuRegistrar.IsAmmInstalled() ? Visibility.Visible : Visibility.Collapsed;
            var (ammMenu, ammProps, ammConv) = PlayerSettings.LoadAmmContextMenu();
            AmmShowMenuToggle.IsOn = ammMenu;
            AmmShowPropertiesToggle.IsOn = ammProps;
            AmmShowConvertToggle.IsOn = ammConv;
            AmmShowPropertiesToggle.IsEnabled = ammMenu;
            AmmShowConvertToggle.IsEnabled = ammMenu;
            ShowRecentToggle.IsOn = PlayerSettings.LoadShowRecentMedia();
            PositionHistoryToggle.IsOn = PlayerSettings.LoadPlaybackPositionHistory();
            AutoResumeToggle.IsOn = ResumeStore.AutoResume;
            AutoResumeToggle.IsEnabled = PositionHistoryToggle.IsOn;
            InternetArtistArtToggle.IsOn = PlayerSettings.LoadInternetArtistArt();
            CacheArtistArtToggle.IsOn = PlayerSettings.LoadCacheArtistArt();
            CacheAlbumArtToggle.IsOn = PlayerSettings.LoadCacheAlbumArt();
            CacheVideoThumbnailsToggle.IsOn = PlayerSettings.LoadCacheVideoThumbnails();
        }
        finally
        {
            initializing = false;
        }
    }

    private void OnShowRecentToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        PlayerSettings.SaveShowRecentMedia(ShowRecentToggle.IsOn);
        ViewModel.RefreshRecentlyPlayed();
    }

    private void OnClearRecentMediaClick(object sender, RoutedEventArgs e)
    {
        ViewModel.ClearRecentlyPlayed();
    }

    private void OnPositionHistoryToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        PlayerSettings.SavePlaybackPositionHistory(PositionHistoryToggle.IsOn);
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
        PlayerSettings.SaveInternetArtistArt(InternetArtistArtToggle.IsOn);
    }

    private void OnCacheArtistArtToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        PlayerSettings.SaveCacheArtistArt(CacheArtistArtToggle.IsOn);
    }

    private void OnClearArtistArtCacheClick(object sender, RoutedEventArgs e)
    {
        ArtworkCache.ClearArtists();
        ArtistCardArtwork.ClearMemory();
        PlayerSettings.NotifyInternetArtistArtChanged();
    }

    private void OnCacheAlbumArtToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        PlayerSettings.SaveCacheAlbumArt(CacheAlbumArtToggle.IsOn);
    }

    private void OnClearAlbumArtCacheClick(object sender, RoutedEventArgs e)
    {
        ArtworkCache.ClearAlbums();
        AlbumCardArtwork.ClearMemory();
    }

    private void OnCacheVideoThumbnailsToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        PlayerSettings.SaveCacheVideoThumbnails(CacheVideoThumbnailsToggle.IsOn);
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
        PlayerSettings.SaveAmmContextMenu(
            menuOn,
            AmmShowPropertiesToggle.IsOn,
            AmmShowConvertToggle.IsOn);
        _ = Task.Run(() =>
        {
            try { ShellContextMenuRegistrar.Register(); }
            catch { }
        });
    }
}
