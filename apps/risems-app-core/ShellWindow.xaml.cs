using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Rise.Amm;
using Rise.App.Player;
using System;
using System.ComponentModel;

namespace Rise.App;

public sealed partial class ShellWindow : Window
{
    private readonly PlayerPage playerPage;
    private HomePage? homePage;
    private SettingsView? inShellSettingsView;
    private bool inShellSettingsOpen;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer captionTimer;
    private readonly MicaBackdrop micaBackdrop = new() { Kind = MicaKind.Base };
    private readonly MicaBackdrop tabbedBackdrop = new() { Kind = MicaKind.BaseAlt };
    private readonly DesktopAcrylicBackdrop acrylicBackdrop = new();
    private bool titleHidden;
    private AppWindowPresenter? windowedPresenter;
    private bool streamDialogOpen;
    private PropertiesWindow? propertiesWindow;
    private ConvertWindow? convertWindow;
    public PlayerViewModel ViewModel { get; }

    public ShellWindow()
    {
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var playback = new MpvPlaybackService();
        ViewModel = new PlayerViewModel(playback, new WindowsFilePicker(handle), new WindowsFolderPicker(handle), new UiDispatcher(DispatcherQueue));
        InitializeComponent();
        playerPage = new PlayerPage(ViewModel, handle);
        homePage = new HomePage(ViewModel);
        PageHost.Content = homePage;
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
        WindowLayout.RequestedTheme = PlayerSettings.LoadTheme();
        AppWindow.Changed += OnAppWindowChanged;
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        SetTitleBar(PlayerTitleBar);
        var iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "App", "App.ico");
        if (System.IO.File.Exists(iconPath))
            AppWindow.SetIcon(iconPath);
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1000, 750));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = 360;
            presenter.PreferredMinimumHeight = 300;
        }
        ViewModel.PropertyChanged += OnPlayerChanged;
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

        if (args.PropertyName is nameof(PlayerViewModel.HasMedia) or nameof(PlayerViewModel.IsImmersive)
            or nameof(PlayerViewModel.IsVisualising) or nameof(PlayerViewModel.Properties)
            or nameof(PlayerViewModel.LayoutMode) or nameof(PlayerViewModel.VisualiserMode)) ShowPage();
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
            : ViewModel.HasMedia ? playerPage : homePage ?? (object)playerPage;
        if (!ReferenceEquals(PageHost.Content, targetPage))
            PageHost.Content = targetPage;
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

    private void OnPropertiesRequested(object? sender, System.EventArgs args)
    {
        var data = ViewModel.CreatePropertiesData();
        if (data == null) return;
        ShowPropertiesWindow(data);
    }

    private void OpenPropertiesForPath(string path)
    {
        if (!ShellContextMenuRegistrar.IsAmmInstalled()) return;
        var data = ViewModel.CreatePropertiesDataForPath(path);
        if (data == null) return;
        ShowPropertiesWindow(data);
    }

    private void ShowPropertiesWindow(MediaTagData data)
    {
        playerPage.HideMenus();
        if (propertiesWindow != null)
        {
            propertiesWindow.Close();
            propertiesWindow = null;
        }
        propertiesWindow = new PropertiesWindow(
            data,
            handle => new WindowsMediaPropertyStorage(handle),
            ViewModel.SaveMediaTagsAsync);
        propertiesWindow.Closed += (_, _) => propertiesWindow = null;
        propertiesWindow.Activate();
    }

    private void OnConvertRequested(object? sender, System.EventArgs args)
    {
        if (!ViewModel.CanOpenFileLocation || ViewModel.Properties == null) return;
        playerPage.HideMenus();
        if (convertWindow != null)
        {
            convertWindow.Activate();
            return;
        }
        convertWindow = new ConvertWindow(
            ViewModel.Properties.Path,
            ViewModel.Properties.IsVideo,
            handle => new WindowsMediaPropertyStorage(handle),
            new MpvMediaConverter());
        convertWindow.Closed += (_, _) => convertWindow = null;
        convertWindow.Activate();
    }

    private void OnSettingsRequested(object? sender, System.EventArgs args)
    {
        playerPage.HideMenus();
        inShellSettingsView ??= new SettingsView(ViewModel, theme => WindowLayout.RequestedTheme = theme);
        inShellSettingsOpen = true;
        ShowPage();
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
        ViewModel.PropertyChanged -= OnPlayerChanged;
        playerPage.ControlsRevealedChanged -= OnControlsRevealedChanged;
        ViewModel.FullScreenRequested -= OnFullScreenRequested;
        ViewModel.StreamRequested -= OnStreamRequested;
        ViewModel.PropertiesRequested -= OnPropertiesRequested;
        ViewModel.ConvertRequested -= OnConvertRequested;
        ViewModel.SettingsRequested -= OnSettingsRequested;
        propertiesWindow?.Close();
        convertWindow?.Close();
        StreamDialog.Hide();
        AppWindow.Changed -= OnAppWindowChanged;
        captionTimer.Stop();
        playerPage.Dispose();
        ViewModel.Dispose();
    }
}
