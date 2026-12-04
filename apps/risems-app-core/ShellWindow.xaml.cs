using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Rise.App.Player;
using Rise.App.Player.Extensions;
using Rise.App.Player.Services;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;

namespace Rise.App;

public sealed class ExtensionUpdateItem
{
    internal ExtensionUpdateItem(CatalogEntry entry)
    {
        Entry = entry;
        Name = entry.Name;
        VersionText = Strings.Format("Ui_Update_Version.Text", entry.Version);
    }

    internal CatalogEntry Entry { get; }
    public string Name { get; }
    public string VersionText { get; }
}

public sealed partial class ShellWindow : Window
{
    private readonly List<ExtensionUpdateItem> pendingUpdates = new();
    private bool updateCheckStarted;
    private bool updateInProgress;
    private string? pendingAppUpdateUrl;

    private readonly PlayerPage playerPage;
    private HomePage? homePage;
    private readonly WelcomePage welcomePage;
    private SettingsView? inShellSettingsView;
    private bool inShellSettingsOpen;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer captionTimer;
    private readonly MicaBackdrop micaBackdrop = new() { Kind = MicaKind.Base };
    private readonly MicaBackdrop tabbedBackdrop = new() { Kind = MicaKind.BaseAlt };
    private readonly DesktopAcrylicBackdrop acrylicBackdrop = new();
    private bool titleHidden;
    private AppWindowPresenter? windowedPresenter;
    private bool streamDialogOpen;
    private bool startupComplete;
    private bool homeExiting;
    private bool pageAnimating;
    private readonly Rise.App.Player.Services.WindowsMediaControls? mediaControls;
    public PlayerViewModel ViewModel { get; }

    public ShellWindow()
    {
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var playback = new MpvPlaybackService();
        ViewModel = new PlayerViewModel(playback, new WindowsFilePicker(handle), new WindowsFolderPicker(handle), new UiDispatcher(DispatcherQueue));
        InitializeComponent();
        playerPage = new PlayerPage(ViewModel, handle);
        homePage = new HomePage(ViewModel);
        homePage.SettingsRequested += (_, _) => OpenShellSettings();
        homePage.PropertiesRequested += (_, path) => OpenPropertiesForPath(path);
        welcomePage = new WelcomePage();
        welcomePage.Initialize(ViewModel);
        welcomePage.GetStartedRequested += (_, _) => ShowPage();
        OpenMenuButton.Flyout = playerPage.OpenFlyout;
        playerPage.AttachRenderer(playback);
        playerPage.ControlsRevealedChanged += OnControlsRevealedChanged;
        ViewModel.FullScreenRequested += OnFullScreenRequested;
        ViewModel.StreamRequested += OnStreamRequested;
        ViewModel.WaitForDiscRequested += async (_, dvd) => await playerPage.ShowWaitForDiscDialogAsync(dvd, WindowLayout.XamlRoot);
        ViewModel.PropertiesRequested += OnPropertiesRequested;
        ViewModel.ConvertRequested += OnConvertRequested;
        ViewModel.SettingsRequested += OnSettingsRequested;
        ViewModel.BackdropChanged += (_, _) => DispatcherQueue.TryEnqueue(ShowPage);
        mediaControls = TryCreateMediaControls(handle);
        if (mediaControls != null)
        {
            mediaControls.CommandRequested += (_, command) => DispatcherQueue.TryEnqueue(async () => await ViewModel.HandleTransportCommandAsync(command));
            ViewModel.TransportStateChanged += (_, _) => UpdateMediaControls();
        }
        WindowLayout.RequestedTheme = PlayerSettings.LoadTheme();
        AppWindow.Changed += OnAppWindowChanged;
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        SetTitleBar(PlayerTitleBar);
        var iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "App", "App.ico");
        if (System.IO.File.Exists(iconPath))
            AppWindow.SetIcon(iconPath);
        var savedSize = PlayerSettings.LoadWindowSize();
        AppWindow.Resize(savedSize is { } size
            ? new Windows.Graphics.SizeInt32(size.Width, size.Height)
            : new Windows.Graphics.SizeInt32(1200, 820));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = 360;
            presenter.PreferredMinimumHeight = 300;
        }
        ViewModel.PropertyChanged += OnPlayerChanged;
        ViewModel.PropertyChanged += OnNotificationChanged;
        PageHost.Shadow = new Microsoft.UI.Xaml.Media.ThemeShadow();
        ToolTipService.SetToolTip(NotificationCopyButton, Strings.Get("Common_Copy.Content"));
        ToolTipService.SetToolTip(NotificationCloseButton, Strings.Get("Common_Ok.Content"));
        captionTimer = DispatcherQueue.CreateTimer();
        captionTimer.Interval = System.TimeSpan.FromMilliseconds(250);
        captionTimer.Tick += (_, _) => UpdateTitleBarVisibility();
        ShowPage();
        Closed += OnClosed;
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(PlayerViewModel.HasMedia) && ViewModel.HasMedia)
            inShellSettingsOpen = false;

        if (args.PropertyName is nameof(PlayerViewModel.HasMedia) or nameof(PlayerViewModel.IsPlaying) or nameof(PlayerViewModel.Properties))
            UpdateMediaControls();

        if (args.PropertyName is nameof(PlayerViewModel.HasMedia) or nameof(PlayerViewModel.IsImmersive)
            or nameof(PlayerViewModel.IsVisualising) or nameof(PlayerViewModel.Properties)
            or nameof(PlayerViewModel.LayoutMode) or nameof(PlayerViewModel.VisualiserMode)
            or nameof(PlayerViewModel.IsBusy)) ShowPage();
    }

    private void OnNotificationChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(PlayerViewModel.Error) or nameof(PlayerViewModel.StatusMessage))
            UpdateNotificationBanner();
    }

    private void OnDismissNotificationClick(object sender, RoutedEventArgs args)
    {
        ViewModel.Error = "";
        ViewModel.StatusMessage = "";
    }

    private void OnCopyNotificationClick(object sender, RoutedEventArgs args)
    {
        var title = NotificationTitle.Text ?? string.Empty;
        var body = NotificationBody.Text ?? string.Empty;
        var text = string.IsNullOrEmpty(body) ? title : $"{title}{Environment.NewLine}{body}";
        var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
        package.SetText(text);
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
        Windows.ApplicationModel.DataTransfer.Clipboard.Flush();
    }

    private async void OnFeedbackButtonClick(object sender, RoutedEventArgs args)
    {
        await Windows.System.Launcher.LaunchUriAsync(new Uri("https://github.com/raynedotstudio/rise-media-player/issues/new/choose"));
    }

    private void UpdateNotificationBanner()
    {
        var hasError = !string.IsNullOrWhiteSpace(ViewModel.Error);
        var hasStatus = !string.IsNullOrWhiteSpace(ViewModel.StatusMessage);
        if (!hasError && !hasStatus)
        {
            if (NotificationBanner.Visibility != Visibility.Visible) return;
            var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
            var duration = new Duration(System.TimeSpan.FromMilliseconds(180));
            var sb = new Storyboard();
            var op = new DoubleAnimation { To = 0, Duration = duration, EasingFunction = ease };
            Storyboard.SetTarget(op, NotificationBanner);
            Storyboard.SetTargetProperty(op, "Opacity");
            sb.Children.Add(op);
            var ty = new DoubleAnimation { To = -18, Duration = duration, EasingFunction = ease };
            Storyboard.SetTarget(ty, NotificationTransform);
            Storyboard.SetTargetProperty(ty, "Y");
            sb.Children.Add(ty);
            sb.Completed += (_, _) =>
            {
                if (string.IsNullOrWhiteSpace(ViewModel.Error) && string.IsNullOrWhiteSpace(ViewModel.StatusMessage))
                    NotificationBanner.Visibility = Visibility.Collapsed;
            };
            sb.Begin();
            return;
        }

        NotificationTitle.Text = hasError ? Strings.Get("Ui_Error_Title.Text") : Strings.Get("Ui_Notice.Text");
        NotificationTitle.Foreground = hasError
            ? Application.Current.Resources["SystemFillColorCriticalBrush"] as Brush
            : Application.Current.Resources["TextFillColorPrimaryBrush"] as Brush;
        NotificationBody.Text = hasError ? ViewModel.Error : ViewModel.StatusMessage;

        var wasCollapsed = NotificationBanner.Visibility != Visibility.Visible;
        NotificationBanner.Visibility = Visibility.Visible;
        if (wasCollapsed)
        {
            NotificationBanner.Opacity = 0;
            NotificationTransform.Y = -18;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var duration = new Duration(System.TimeSpan.FromMilliseconds(220));
            var sb = new Storyboard();
            var op = new DoubleAnimation { From = 0, To = 1, Duration = duration, EasingFunction = ease };
            Storyboard.SetTarget(op, NotificationBanner);
            Storyboard.SetTargetProperty(op, "Opacity");
            sb.Children.Add(op);
            var ty = new DoubleAnimation { From = -18, To = 0, Duration = duration, EasingFunction = ease };
            Storyboard.SetTarget(ty, NotificationTransform);
            Storyboard.SetTargetProperty(ty, "Y");
            sb.Children.Add(ty);
            sb.Begin();
        }
    }

    /// <summary>Called once launch routing (including any open-with media) has been started.</summary>
    public void CompleteStartup()
    {
        startupComplete = true;
        ShowPage();
        if (!updateCheckStarted)
        {
            updateCheckStarted = true;
            _ = CheckForAppUpdateAsync();
            _ = CheckForExtensionUpdatesAsync();
        }
    }

    private async Task CheckForAppUpdateAsync()
    {
        var release = await AppUpdateService.FindUpdateAsync();
        if (release is null) return;

        DispatcherQueue.TryEnqueue(() =>
        {
            pendingAppUpdateUrl = release.PageUrl;
            AppUpdateDialog.Title = Strings.Get("Ui_AppUpdate_Title.Text");
            AppUpdateDialog.PrimaryButtonText = Strings.Get("Ui_AppUpdate_Open.Text");
            AppUpdateDialog.CloseButtonText = Strings.Get("Ui_Update_Later.Text");
            AppUpdateMessage.Text = Strings.Format("Ui_AppUpdate_Body.Text", release.Version);
            _ = AppUpdateDialog.ShowAsync();
        });
    }

    private async void OnAppUpdateOpenClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (pendingAppUpdateUrl is null) return;
        await Windows.System.Launcher.LaunchUriAsync(new Uri(pendingAppUpdateUrl));
    }

    private async Task CheckForExtensionUpdatesAsync()
    {
        try
        {
            var updates = await ExtensionStore.FindUpdatesAsync();
            if (updates.Count == 0) return;

            DispatcherQueue.TryEnqueue(() =>
            {
                pendingUpdates.Clear();
                pendingUpdates.AddRange(updates.Select(entry => new ExtensionUpdateItem(entry)));
                ExtensionUpdateList.ItemsSource = pendingUpdates;
                ExtensionUpdateDialog.Title = Strings.Get("Ui_Update_Title.Text");
                ExtensionUpdateMessage.Text = Strings.Get("Ui_Update_Body.Text");
                ExtensionUpdateDialog.PrimaryButtonText = Strings.Get("Ui_Update_All.Text");
                ExtensionUpdateDialog.CloseButtonText = Strings.Get("Ui_Update_Later.Text");
                _ = ExtensionUpdateDialog.ShowAsync();
            });
        }
        catch (Exception)
        {
            // Update checks are best effort; a network failure should not affect startup.
        }
    }

    private async void OnUpdateAllClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (updateInProgress) { args.Cancel = true; return; }
        args.Cancel = true;
        updateInProgress = true;
        try
        {
            foreach (var item in pendingUpdates.ToList())
                await InstallUpdateAsync(item);
        }
        finally
        {
            updateInProgress = false;
        }
        if (pendingUpdates.Count == 0) ExtensionUpdateDialog.Hide();
    }

    private async void OnUpdateOneClick(object sender, RoutedEventArgs args)
    {
        if (updateInProgress) return;
        if (sender is not FrameworkElement { Tag: ExtensionUpdateItem item }) return;
        updateInProgress = true;
        try
        {
            await InstallUpdateAsync(item);
        }
        finally
        {
            updateInProgress = false;
        }
        if (pendingUpdates.Count == 0) ExtensionUpdateDialog.Hide();
    }

    private async Task InstallUpdateAsync(ExtensionUpdateItem item)
    {
        var installed = await ViewModel.InstallFromCatalogAsync(item.Entry);
        if (!installed) return;
        pendingUpdates.Remove(item);
    }

    private void OnBackButtonClick(object sender, RoutedEventArgs e)
    {
        if (inShellSettingsOpen)
        {
            inShellSettingsOpen = false;
            ShowPage();
            return;
        }

        ViewModel.CloseMediaCommand.Execute(null);
    }

    private void OpenShellSettings()
    {
        inShellSettingsView ??= new SettingsView(ViewModel, theme => WindowLayout.RequestedTheme = theme);
        inShellSettingsOpen = true;
        ShowPage();
    }

    private void ShowPage()
    {
        if (ViewModel.IsFullScreen && !ViewModel.HasMedia) SetFullScreen(false);
        var musicAcrylic = ViewModel.HasMedia && ViewModel.Properties?.IsVideo != true
            && !ViewModel.IsVisualising;
        SystemBackdrop targetBackdrop = musicAcrylic
            ? PlayerSettings.LoadNowPlayingBackdrop() switch
            {
                "Mica" => micaBackdrop,
                "Tabbed" => tabbedBackdrop,
                _ => acrylicBackdrop
            }
            : micaBackdrop;
        if (!ReferenceEquals(SystemBackdrop, targetBackdrop))
            SystemBackdrop = targetBackdrop;
        PlayerTitleBar.Visibility = ViewModel.IsFullScreen ? Visibility.Collapsed : Visibility.Visible;
        TitleBarRow.Height = new GridLength(ViewModel.IsFullScreen ? 0 : 48);
        WindowLayout.Background = ViewModel.IsFullScreen && !musicAcrylic ? new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Black) : null;
        object targetPage = inShellSettingsOpen && inShellSettingsView != null ? inShellSettingsView
            : ViewModel.HasMedia ? playerPage
            : !startupComplete || ViewModel.IsBusy ? LoadingRing
            : !PlayerSettings.LoadHasSeenWelcome() ? welcomePage
            : homePage ?? (object)playerPage;
        if (homeExiting || pageAnimating)
        {
            // A page is animating out; the next page is applied when the animation completes.
        }
        else if (ReferenceEquals(PageHost.Content, homePage) && homePage != null && ReferenceEquals(targetPage, LoadingRing))
        {
            homeExiting = true;
            HoverAnimation.FadeOut(homePage, FinishHomeExit);
        }
        else if (!ReferenceEquals(PageHost.Content, targetPage))
        {
            SwapPage(targetPage);
        }
        NavButtons.Visibility = ViewModel.HasMedia || inShellSettingsOpen ? Visibility.Visible : Visibility.Collapsed;
        OpenMenuButton.Visibility = ViewModel.HasMedia ? Visibility.Visible : Visibility.Collapsed;
        var underTitleBar = ReferenceEquals(targetPage, playerPage);
        Grid.SetRow(PageHost, underTitleBar ? 0 : 1);
        Grid.SetRowSpan(PageHost, underTitleBar ? 2 : 1);
        if (!ViewModel.IsFullScreen)
            SetTitleBar(PlayerTitleBar);
        PlayerTitleBar.RequestedTheme = ViewModel.HasMedia && (ViewModel.Properties?.IsVideo == true || ViewModel.IsVisualising) ? ElementTheme.Dark : ElementTheme.Default;
        var video = ViewModel.HasMedia && ViewModel.Properties?.IsVideo == true;
        PlayerTitleBar.Title = !ViewModel.HasMedia || ViewModel.LayoutMode == PlayerLayoutMode.WindowsMediaPlayer
            ? "Rise Media Player"
            : video ? (ViewModel.Properties?.Title ?? "Rise Media Player") : "Now playing";
        PlayerTitleBar.Background = null;
        if (video) captionTimer?.Start(); else captionTimer?.Stop();
        UpdateTitleBarVisibility();
    }

    private const double PageSlideDistance = 24;

    /// <summary>
    /// Swaps the page host content. Opening the player or settings fades in while sliding up; closing the player
    /// fades out while sliding down. Other changes use the default crossfade.
    /// </summary>
    private void SwapPage(object targetPage)
    {
        var outgoing = PageHost.Content as FrameworkElement;
        bool closingPlayer = ReferenceEquals(outgoing, playerPage) && !ReferenceEquals(targetPage, playerPage);
        bool slideUp = ReferenceEquals(targetPage, playerPage) || ReferenceEquals(targetPage, inShellSettingsView);

        if (closingPlayer && outgoing != null)
        {
            pageAnimating = true;
            AnimatePage(outgoing, 0, PageSlideDistance, 1, 0, 220, () =>
            {
                pageAnimating = false;
                ResetPageVisual(outgoing);
                // Clear the closed player so the next ShowPage swaps in the target instead of closing it again.
                PageHost.Content = null;
                ShowPage();
            });
            return;
        }

        PageHost.Content = targetPage;
        if (targetPage is FrameworkElement incoming)
            AnimatePageIn(incoming, slideUp);
    }

    private void AnimatePageIn(FrameworkElement page, bool slideUp)
    {
        var offset = slideUp ? PageSlideDistance : 0;
        if (!slideUp)
        {
            ResetPageVisual(page);
            return;
        }
        pageAnimating = true;
        AnimatePage(page, offset, 0, 0, 1, 260, () => { pageAnimating = false; ResetPageVisual(page); });
    }

    private void ResetPageVisual(FrameworkElement page)
    {
        page.Opacity = 1;
        if (page.RenderTransform is TranslateTransform t) t.Y = 0;
    }

    private Storyboard? pageStoryboard;

    private void AnimatePage(FrameworkElement page, double fromY, double toY, double fromOpacity, double toOpacity, int milliseconds, Action completed)
    {
        pageStoryboard?.Stop();
        pageStoryboard = null;

        if (page.RenderTransform is not TranslateTransform transform)
        {
            transform = new TranslateTransform();
            page.RenderTransform = transform;
        }
        transform.Y = fromY;
        page.Opacity = fromOpacity;

        var duration = new Duration(System.TimeSpan.FromMilliseconds(milliseconds));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var sb = new Storyboard();
        var y = new DoubleAnimation { From = fromY, To = toY, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(y, transform);
        Storyboard.SetTargetProperty(y, "Y");
        sb.Children.Add(y);
        var o = new DoubleAnimation { From = fromOpacity, To = toOpacity, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(o, page);
        Storyboard.SetTargetProperty(o, "Opacity");
        sb.Children.Add(o);
        sb.Completed += (_, _) =>
        {
            if (ReferenceEquals(pageStoryboard, sb)) pageStoryboard = null;
            completed();
        };
        pageStoryboard = sb;
        sb.Begin();
    }

    private void FinishHomeExit()
    {
        homeExiting = false;
        if (homePage != null) homePage.Opacity = 1;
        // Show the spinner while the media loads; ShowPage then swaps in the player when it is ready.
        PageHost.Content = LoadingRing;
        ShowPage();
    }

    private void OnControlsRevealedChanged(object? sender, System.EventArgs args) => UpdateTitleBarVisibility();

    private void UpdateTitleBarVisibility()
    {
        if (ViewModel.IsFullScreen)
        {
            titleHidden = false;
            return;
        }
        var video = ViewModel.HasMedia && ViewModel.Properties?.IsVideo == true;
        var hidden = ViewModel.HasMedia && !playerPage.ControlsRevealed;
        var targetHeight = hidden ? TitleBarHeightOption.Collapsed : TitleBarHeightOption.Tall;
        if (AppWindow.TitleBar.PreferredHeightOption != targetHeight)
            AppWindow.TitleBar.PreferredHeightOption = targetHeight;
        if (hidden)
        {
            if (!titleHidden)
            {
                PlayerTitleBar.IsHitTestVisible = false;
                HoverAnimation.FadeOut(PlayerTitleBar, () =>
                {
                    if (titleHidden) PlayerTitleBar.Visibility = Visibility.Collapsed;
                });
            }
        }
        else
        {
            PlayerTitleBar.Visibility = Visibility.Visible;
            PlayerTitleBar.IsHitTestVisible = true;
            if (titleHidden && ViewModel.HasMedia)
                HoverAnimation.FadeIn(PlayerTitleBar);
            else
                PlayerTitleBar.Opacity = 1;
        }
        titleHidden = hidden;
        var transparent = Windows.UI.Color.FromArgb(0, 0, 0, 0);
        var caption = AppWindow.TitleBar;
        Windows.UI.Color? foreground = null;
        if (video)
        {
            var scale = PlayerTitleBar.XamlRoot?.RasterizationScale ?? 1;
            var light = playerPage.CaptionNeedsLightForeground(caption.RightInset / scale, PlayerTitleBar.ActualHeight);
            foreground = light ? Windows.UI.Color.FromArgb(255, 255, 255, 255) : Windows.UI.Color.FromArgb(255, 0, 0, 0);
            var titleLight = playerPage.TitleNeedsLightForeground(System.Math.Max(1, PlayerTitleBar.ActualWidth - caption.RightInset / scale), PlayerTitleBar.ActualHeight);
            PlayerTitleBar.RequestedTheme = titleLight ? ElementTheme.Dark : ElementTheme.Light;
            PlayerTitleBar.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(titleLight
                ? Windows.UI.Color.FromArgb(255, 255, 255, 255) : Windows.UI.Color.FromArgb(255, 0, 0, 0));
        }
        else if (ViewModel.IsVisualising)
        {
            foreground = Windows.UI.Color.FromArgb(255, 255, 255, 255);
            PlayerTitleBar.ClearValue(Control.ForegroundProperty);
        }
        else
        {
            PlayerTitleBar.ClearValue(Control.ForegroundProperty);
        }
        caption.ButtonForegroundColor = hidden ? transparent : foreground;
        caption.ButtonInactiveForegroundColor = hidden ? transparent : foreground;
        caption.ButtonBackgroundColor = transparent;
        caption.ButtonInactiveBackgroundColor = transparent;
        caption.ButtonHoverForegroundColor = hidden ? transparent : null;
        caption.ButtonHoverBackgroundColor = hidden ? transparent : null;
        caption.ButtonPressedForegroundColor = hidden ? transparent : null;
        caption.ButtonPressedBackgroundColor = hidden ? transparent : null;
    }

    private void OnFullScreenRequested(object? sender, System.EventArgs args) => SetFullScreen(!ViewModel.IsFullScreen);

    private void SetFullScreen(bool fullScreen)
    {
        if (fullScreen && !ViewModel.HasMedia) return;
        if (fullScreen == (AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen)) return;
        if (fullScreen)
        {
            windowedPresenter = AppWindow.Presenter;
            SetTitleBar(null);
            ExtendsContentIntoTitleBar = false;
            AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        }
        else
        {
            if (windowedPresenter != null) AppWindow.SetPresenter(windowedPresenter);
            else AppWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
            windowedPresenter = null;
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(PlayerTitleBar);
        }
        ViewModel.IsFullScreen = AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;
        ShowPage();
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (!args.DidPresenterChange) return;
        ViewModel.IsFullScreen = sender.Presenter.Kind == AppWindowPresenterKind.FullScreen;
        ShowPage();
    }

    private static WindowsMediaControls? TryCreateMediaControls(IntPtr handle)
    {
        try { return new WindowsMediaControls(handle); }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"SMTC init failed: {ex}");
            return null;
        }
    }

    private string? lastMetadataPath;

    private void UpdateMediaControls()
    {
        if (mediaControls == null) return;
        mediaControls.SetPlaybackStatus(ViewModel.IsPlaying, ViewModel.HasMedia);
        var props = ViewModel.Properties;
        if (props != null && props.Path != lastMetadataPath)
        {
            lastMetadataPath = props.Path;
            mediaControls.SetMetadata(props.Title, props.Artist, props.Album, props.AlbumArt, props.IsStream);
        }
    }

    private void OnPropertiesRequested(object? sender, System.EventArgs args)
    {
        var data = ViewModel.CreatePropertiesData();
        if (data == null) return;
        ShowPropertiesWindow(data);
    }

    private void OpenPropertiesForPath(string path)
    {
        if (Player.Extensions.AmmExtensionHost.Provider == null) return;
        var data = ViewModel.CreatePropertiesDataForPath(path);
        if (data == null) return;
        ShowPropertiesWindow(data);
    }

    private void ShowPropertiesWindow(Rise.Amm.MediaTagData data)
    {
        var amm = Player.Extensions.AmmExtensionHost.Provider;
        if (amm == null) return;
        playerPage.HideMenus();
        amm.ShowProperties(
            data,
            handle => new Player.WindowsMediaPropertyStorage(handle),
            ViewModel.SaveMediaTagsAsync,
            Player.Extensions.LyricsExtensionHost.Provider);
    }

    private void OnConvertRequested(object? sender, System.EventArgs args)
    {
        if (!ViewModel.CanOpenFileLocation || ViewModel.Properties == null) return;
        var amm = Player.Extensions.AmmExtensionHost.Provider;
        if (amm == null) return;
        playerPage.HideMenus();
        amm.ShowConvert(
            ViewModel.Properties.Path,
            ViewModel.Properties.IsVideo,
            handle => new Player.WindowsMediaPropertyStorage(handle),
            new Player.MpvMediaConverter());
    }

    private void OnSettingsRequested(object? sender, System.EventArgs args)
    {
        playerPage.HideMenus();
        playerPage.OpenSettingsSidebar();
    }

    private async void OnStreamRequested(object? sender, System.EventArgs args)
    {
        if (streamDialogOpen) return;
        streamDialogOpen = true;
        StreamDialog.XamlRoot = WindowLayout.XamlRoot;
        playerPage.HideMenus();
        try { await StreamDialog.ShowAsync(ContentDialogPlacement.Popup); }
        catch (System.InvalidOperationException ex) { ViewModel.Error = $"Unable to open stream dialog: {ex.Message}"; }
        finally { streamDialogOpen = false; }
    }

    private async void OnStreamPlayClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            await ViewModel.OpenStreamCommand.ExecuteAsync(null);
            args.Cancel = ViewModel.StreamError.Length > 0;
        }
        finally { deferral.Complete(); }
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key == Windows.System.VirtualKey.Escape && ViewModel.IsFullScreen)
        {
            SetFullScreen(false);
            args.Handled = true;
            return;
        }
        if (args.Key == Windows.System.VirtualKey.F11 && ViewModel.HasMedia)
        {
            SetFullScreen(!ViewModel.IsFullScreen);
            args.Handled = true;
            return;
        }
        if (ViewModel.HasMedia) playerPage.HandleKeyDown(args);
    }

    private void OnBackPointerEntered(object sender, PointerRoutedEventArgs args) { if (BackAnimatedIcon.Visibility == Visibility.Visible) AnimatedIcon.SetState(BackAnimatedIcon, "PointerOver"); }
    private void OnBackPointerExited(object sender, PointerRoutedEventArgs args) { if (BackAnimatedIcon.Visibility == Visibility.Visible) AnimatedIcon.SetState(BackAnimatedIcon, "Normal"); }
    private void OnBackPointerPressed(object sender, PointerRoutedEventArgs args) { if (BackAnimatedIcon.Visibility == Visibility.Visible) AnimatedIcon.SetState(BackAnimatedIcon, "Pressed"); }
    private void OnBackPointerReleased(object sender, PointerRoutedEventArgs args) { if (BackAnimatedIcon.Visibility == Visibility.Visible) AnimatedIcon.SetState(BackAnimatedIcon, "PointerOver"); }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        if (AppWindow.Presenter.Kind == AppWindowPresenterKind.Overlapped)
            PlayerSettings.SaveWindowSize(AppWindow.Size.Width, AppWindow.Size.Height);
        ViewModel.PropertyChanged -= OnPlayerChanged;
        mediaControls?.Dispose();
        playerPage.ControlsRevealedChanged -= OnControlsRevealedChanged;
        ViewModel.FullScreenRequested -= OnFullScreenRequested;
        ViewModel.StreamRequested -= OnStreamRequested;
        ViewModel.PropertiesRequested -= OnPropertiesRequested;
        ViewModel.ConvertRequested -= OnConvertRequested;
        ViewModel.SettingsRequested -= OnSettingsRequested;
        StreamDialog.Hide();
        AppWindow.Changed -= OnAppWindowChanged;
        captionTimer.Stop();
        playerPage.Dispose();
        ViewModel.Dispose();
    }
}
