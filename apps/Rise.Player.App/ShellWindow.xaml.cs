using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Rise.App.Player;
using Rise.App.Player.Extensions;
using Rise.App.Player.Services;
using Rise.App.Player.ViewModels;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;

namespace Rise.App;

public sealed partial class ShellWindow : Window
{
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
    private bool noticeAtBottom;
    private readonly Rise.App.Player.Services.WindowsMediaControls? mediaControls;
    public PlayerViewModel ViewModel { get; }
    private readonly UpdateViewModel updates;

    public ShellWindow()
    {
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var playback = new MpvPlaybackService();
        ViewModel = new PlayerViewModel(playback, new WindowsFilePicker(handle), new WindowsFolderPicker(handle), new UiDispatcher(DispatcherQueue), new WindowsClipboardImage());
        updates = new UpdateViewModel(ViewModel);
        updates.AppUpdateAvailable += OnAppUpdateAvailable;
        updates.ExtensionUpdatesAvailable += OnExtensionUpdatesAvailable;
        updates.ExtensionUpdatesCleared += OnExtensionUpdatesCleared;
        InitializeComponent();
        SetNoticeAtBottom(PlayerSettingsStore.Instance.LoadNoticeAtBottom());
        PlayerSettingsStore.Instance.NoticePositionChanged += atBottom => DispatcherQueue.TryEnqueue(() => SetNoticeAtBottom(atBottom));
        playerPage = new PlayerPage(ViewModel, handle);
        homePage = new HomePage(ViewModel);
        homePage.SettingsRequested += (_, _) => OpenShellSettings();
        homePage.ContentHubRequested += (_, _) => OpenContentHub();
        welcomePage = new WelcomePage();
        welcomePage.Initialize(ViewModel);
        welcomePage.GetStartedRequested += (_, _) => ShowPage();
        OpenMenuButton.Flyout = playerPage.OpenFlyout;
        playerPage.AttachRenderer(playback);
        playerPage.ControlsRevealedChanged += OnControlsRevealedChanged;
        ViewModel.FullScreenRequested += OnFullScreenRequested;
        ViewModel.PlayerWindowRequested += (_, _) => DispatcherQueue.TryEnqueue(ShowPlayerWindow);
        ViewModel.StreamRequested += OnStreamRequested;
        ViewModel.WaitForDiscRequested += async (_, dvd) => await playerPage.ShowWaitForDiscDialogAsync(dvd, WindowLayout.XamlRoot);
        ViewModel.SettingsRequested += OnSettingsRequested;
        ViewModel.VideoSizeReady += OnVideoSizeReady;
        ViewModel.BackdropChanged += (_, _) => DispatcherQueue.TryEnqueue(ShowPage);
        mediaControls = TryCreateMediaControls(handle);
        if (mediaControls != null)
        {
            mediaControls.CommandRequested += (_, command) => DispatcherQueue.TryEnqueue(async () => await ViewModel.HandleTransportCommandAsync(command));
            ViewModel.TransportStateChanged += (_, _) => UpdateMediaControls();
        }
        WindowLayout.RequestedTheme = PlayerSettingsStore.Instance.LoadTheme();
        PlayerSettingsStore.Instance.AppThemeChanged += OnAppThemeChanged;
        WindowLayout.ActualThemeChanged += OnWindowActualThemeChanged;
        AppWindow.Changed += OnAppWindowChanged;
        AppWindow.Closing += OnAppWindowClosing;
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        SetTitleBar(PlayerTitleBar);
        var iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "App", "App.ico");
        if (System.IO.File.Exists(iconPath))
            AppWindow.SetIcon(iconPath);
        var savedSize = PlayerSettingsStore.Instance.LoadWindowSize();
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
            or nameof(PlayerViewModel.VisualiserMode)
            or nameof(PlayerViewModel.IsBusy)) ShowPage();
    }

    private void OnNotificationChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(PlayerViewModel.Error) or nameof(PlayerViewModel.StatusMessage) or nameof(PlayerViewModel.RestartPending) or nameof(PlayerViewModel.ResumeOfferMs))
            UpdateNotificationBanner();
    }

    private void OnCopyNoticeClick(object sender, RoutedEventArgs args)
    {
        if (((FrameworkElement)sender).Tag is not NoticeItem notice) return;
        var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
        package.SetText(notice.CopyText);
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
    }

    private void OnNoticeActionClick(object sender, RoutedEventArgs args)
    {
        if (((FrameworkElement)sender).Tag is not NoticeItem notice) return;
        switch (notice.Action)
        {
            case NoticeAction.OpenExtensions:
                OpenShellSettings();
                break;
            case NoticeAction.Restart:
                Microsoft.Windows.AppLifecycle.AppInstance.Restart(string.Empty);
                break;
            case NoticeAction.Resume:
                ViewModel.AcceptResumeOffer();
                break;
        }
    }

    // Dismisses one notice. The matching source is cleared so the notice does not come back on the next refresh.
    private void OnNoticeDismissClick(object sender, RoutedEventArgs args)
    {
        if (((FrameworkElement)sender).Tag is not NoticeItem notice) return;
        DismissNoticeCard(notice, (DependencyObject)sender);
    }

    private void DismissNoticeCard(NoticeItem notice, DependencyObject? origin = null)
    {
        if (notice.IsDismissing) return;
        notice.IsDismissing = true;

        // Slide the card out first; the source is cleared when the animation completes.
        var card = origin != null ? FindNoticeCard(origin) : FindNoticeCardFor(notice);
        if (card == null)
        {
            ClearNoticeSource(notice);
            return;
        }

        card.IsHitTestVisible = false;
        var transform = new TranslateTransform();
        card.RenderTransform = transform;
        var duration = new Duration(System.TimeSpan.FromMilliseconds(180));
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var sb = new Storyboard();
        var slide = new DoubleAnimation { From = 0, To = NoticeOffset(-40), Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(slide, transform);
        Storyboard.SetTargetProperty(slide, "Y");
        sb.Children.Add(slide);
        var fade = new DoubleAnimation { From = 1, To = 0, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(fade, card);
        Storyboard.SetTargetProperty(fade, "Opacity");
        sb.Children.Add(fade);
        sb.Completed += (_, _) => ClearNoticeSource(notice);
        sb.Begin();
    }

    // Auto-dismiss: a shared timer fills each notice's bar, and the notice closes with the same animation as its X button.
    private DispatcherQueueTimer? noticeTimer;
    private DateTime noticeLastTick;

    private void StartNoticeTimer()
    {
        noticeTimer ??= CreateNoticeTimer();
        noticeLastTick = DateTime.UtcNow;
        if (!noticeTimer.IsRunning) noticeTimer.Start();
    }

    private void StopNoticeTimer() => noticeTimer?.Stop();

    private DispatcherQueueTimer CreateNoticeTimer()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(50);
        timer.Tick += (_, _) => TickNotices();
        return timer;
    }

    private void TickNotices()
    {
        var now = DateTime.UtcNow;
        var elapsed = now - noticeLastTick;
        noticeLastTick = now;
        var timeoutMs = PlayerSettingsStore.Instance.LoadNoticeTimeoutSeconds() * 1000.0;
        if (timeoutMs <= 0 || NotificationList.ItemsSource is not List<NoticeItem> items)
        {
            StopNoticeTimer();
            return;
        }

        var anyRunning = false;
        foreach (var item in items.ToList())
        {
            if (item.ShowProgress != Visibility.Visible || item.IsPaused || item.IsDismissing) continue;
            anyRunning = true;
            item.Progress = Math.Min(100, item.Progress + elapsed.TotalMilliseconds / timeoutMs * 100);
            if (item.Progress >= 100) DismissNoticeCard(item);
        }

        if (!anyRunning) StopNoticeTimer();
    }

    private void OnNoticeCardPointerEntered(object sender, PointerRoutedEventArgs args)
    {
        if (((FrameworkElement)sender).DataContext is NoticeItem notice) notice.IsPaused = true;
    }

    private void OnNoticeCardPointerExited(object sender, PointerRoutedEventArgs args)
    {
        if (((FrameworkElement)sender).DataContext is NoticeItem notice) notice.IsPaused = false;
    }

    // Vertical offset for slide animations: the notice moves away from its edge (up when at the top, down at the bottom).
    private int NoticeOffset(int distance) => noticeAtBottom ? -distance : distance;

    /// <summary>Moves the notice bar to the bottom or top of the window.</summary>
    public void SetNoticeAtBottom(bool atBottom)
    {
        noticeAtBottom = atBottom;
        NotificationList.VerticalAlignment = atBottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        NotificationList.Margin = atBottom ? new Thickness(48, 0, 48, 56) : new Thickness(48, 56, 48, 0);
    }

    private void ClearNoticeSource(NoticeItem notice)
    {
        if (ReferenceEquals(notice, noticeError)) ViewModel.Error = "";
        if (ReferenceEquals(notice, noticeStatus)) ViewModel.StatusMessage = "";
        if (ReferenceEquals(notice, noticeRestart)) ViewModel.RestartPending = false;
        if (ReferenceEquals(notice, noticeResume)) ViewModel.DismissResumeOffer();
    }

    private FrameworkElement? FindNoticeCardFor(NoticeItem notice)
    {
        for (var i = 0; i < NotificationList.Items.Count; i++)
        {
            if (NotificationList.ContainerFromIndex(i) is not FrameworkElement container) continue;
            if (container.DataContext == notice) return FindDescendantCard(container);
        }
        return null;
    }

    private static FrameworkElement? FindDescendantCard(DependencyObject parent)
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is Border { DataContext: NoticeItem } border) return border;
            if (FindDescendantCard(child) is { } found) return found;
        }
        return null;
    }

    // The card is the item-level Border whose DataContext is the clicked notice.
    private static FrameworkElement? FindNoticeCard(DependencyObject child)
    {
        DependencyObject? current = child;
        while (current != null)
        {
            if (current is Border { DataContext: NoticeItem } border) return border;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    // Current card for each notice source, so dismissing one card clears only its own source.
    private NoticeItem? noticeError;
    private NoticeItem? noticeStatus;
    private NoticeItem? noticeRestart;
    private NoticeItem? noticeResume;

    private static readonly string[] ExtensionStatusKeys =
    {
        "Vm_Installed_Extension.Text", "Vm_Removed.Text", "Vm_Removed_Pending_Restart.Text", "Vm_Loaded_Plugins.Text",
    };

    private static bool IsExtensionStatus(string message) =>
        ExtensionStatusKeys.Any(key => MatchesFormattedString(key, message)) ||
        message.Contains(Strings.Get("Settings_Extensions.Header"), StringComparison.OrdinalIgnoreCase);

    // A formatted resource matches when the literal text around each {n} placeholder appears in order.
    private static bool MatchesFormattedString(string key, string message)
    {
        var pattern = System.Text.RegularExpressions.Regex.Escape(Strings.Get(key));
        pattern = System.Text.RegularExpressions.Regex.Replace(pattern, @"\\\{\d+\}", ".*?");
        return System.Text.RegularExpressions.Regex.IsMatch(message, "^" + pattern + "$");
    }

    private static string FormatResumeTime(long milliseconds) => PlayerViewModel.FormatTime(milliseconds);

    private void UpdateNotificationBanner()
    {
        var hasError = !string.IsNullOrWhiteSpace(ViewModel.Error);
        var hasStatus = !string.IsNullOrWhiteSpace(ViewModel.StatusMessage);
        var needsRestart = ViewModel.RestartPending;

        var brushCritical = Application.Current.Resources["SystemFillColorCriticalBrush"] as Brush;
        var brushPrimary = Application.Current.Resources["TextFillColorPrimaryBrush"] as Brush;

        noticeError = hasError
            ? new NoticeItem(Strings.Get("Ui_Error_Title.Text"), ViewModel.Error, "\uE783", brushCritical, isError: true)
            : null;

        noticeStatus = null;
        if (hasStatus)
        {
            var extension = IsExtensionStatus(ViewModel.StatusMessage);
            noticeStatus = new NoticeItem(
                Strings.Get("Ui_Notice.Text"),
                ViewModel.StatusMessage,
                extension ? "\uE71D" : "\uE946",
                brushPrimary,
                extension ? NoticeAction.OpenExtensions : NoticeAction.None,
                showTitle: false);
        }

        noticeRestart = needsRestart && !hasError
            ? new NoticeItem(Strings.Get("Ui_Notice.Text"), Strings.Get("Settings_Language_RestartButton.Content"), "\uE72C", brushPrimary, NoticeAction.Restart, showTitle: false)
            : null;

        var resumeMs = ViewModel.ResumeOfferMs;
        noticeResume = resumeMs > 0 && !hasError
            ? new NoticeItem(Strings.Get("Ui_Notice.Text"), Strings.Format("Ui_Resume_Body.Text", FormatResumeTime(resumeMs)), "\uE768", brushPrimary, NoticeAction.Resume, showTitle: false)
            : null;

        var items = new List<NoticeItem>();
        if (noticeError != null) items.Add(noticeError);
        if (noticeStatus != null) items.Add(noticeStatus);
        if (noticeRestart != null) items.Add(noticeRestart);
        if (noticeResume != null) items.Add(noticeResume);

        if (items.Count == 0)
        {
            StopNoticeTimer();
            if (NotificationList.Visibility != Visibility.Visible) return;
            NotificationList.Visibility = Visibility.Collapsed;
            NotificationList.ItemsSource = null;
            return;
        }

        // Errors and restart prompts stay until closed; the timeout applies to the rest.
        var timeoutSeconds = PlayerSettingsStore.Instance.LoadNoticeTimeoutSeconds();
        foreach (var item in items)
        {
            item.ShowProgress = timeoutSeconds > 0 && !item.IsError && !ReferenceEquals(item, noticeRestart) ? Visibility.Visible : Visibility.Collapsed;
            item.Progress = 0;
        }

        NotificationList.ItemsSource = items;
        if (items.Any(i => i.ShowProgress == Visibility.Visible)) StartNoticeTimer();
        var wasCollapsed = NotificationList.Visibility != Visibility.Visible;
        NotificationList.Visibility = Visibility.Visible;
        if (wasCollapsed)
        {
            NotificationList.Opacity = 0;
            NotificationListTransform.Y = NoticeOffset(-18);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var duration = new Duration(System.TimeSpan.FromMilliseconds(220));
            var sb = new Storyboard();
            var op = new DoubleAnimation { From = 0, To = 1, Duration = duration, EasingFunction = ease };
            Storyboard.SetTarget(op, NotificationList);
            Storyboard.SetTargetProperty(op, "Opacity");
            sb.Children.Add(op);
            var ty = new DoubleAnimation { From = NoticeOffset(-18), To = 0, Duration = duration, EasingFunction = ease };
            Storyboard.SetTarget(ty, NotificationListTransform);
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
        updates.Start();
    }

    private void OnAppUpdateAvailable(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(() =>
    {
        AppUpdateDialog.Title = Strings.Get("Ui_AppUpdate_Title.Text");
        AppUpdateDialog.PrimaryButtonText = Strings.Get("Ui_AppUpdate_Open.Text");
        AppUpdateDialog.CloseButtonText = Strings.Get("Ui_Update_Later.Text");
        AppUpdateMessage.Text = Strings.Format("Ui_AppUpdate_Body.Text", updates.AppUpdateVersion);
        _ = AppUpdateDialog.ShowAsync();
    });

    private async void OnAppUpdateOpenClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (updates.AppUpdateUrl is null) return;
        await ErrorDialog.Guard(WindowLayout.XamlRoot, () => Windows.System.Launcher.LaunchUriAsync(new Uri(updates.AppUpdateUrl)).AsTask());
    }

    private void OnExtensionUpdatesAvailable(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(() =>
    {
        ExtensionUpdateList.ItemsSource = updates.PendingUpdates;
        ExtensionUpdateDialog.Title = Strings.Get("Ui_Update_Title.Text");
        ExtensionUpdateMessage.Text = Strings.Get("Ui_Update_Body.Text");
        ExtensionUpdateDialog.PrimaryButtonText = Strings.Get("Ui_Update_All.Text");
        ExtensionUpdateDialog.CloseButtonText = Strings.Get("Ui_Update_Later.Text");
        _ = ExtensionUpdateDialog.ShowAsync();
    });

    private void OnExtensionUpdatesCleared(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(ExtensionUpdateDialog.Hide);

    private async void OnUpdateAllClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        await ErrorDialog.Guard(WindowLayout.XamlRoot, updates.UpdateAllAsync);
    }

    private async void OnUpdateOneClick(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { Tag: ExtensionUpdateItem item })
            await ErrorDialog.Guard(WindowLayout.XamlRoot, () => updates.UpdateOneAsync(item));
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

    private ContentHubWindow? contentHubWindow;

    // The content hub takes the place of this window. The shell is hidden rather than closed, because closing it disposes the shared player.
    private void OpenContentHub()
    {
        if (contentHubWindow == null)
        {
            contentHubWindow = new ContentHubWindow(ViewModel, PlayerSettingsStore.Instance, () => ViewModel, theme => WindowLayout.RequestedTheme = theme);
            contentHubWindow.Closed += (_, _) =>
            {
                contentHubWindow = null;
                DispatcherQueue.TryEnqueue(ShowPlayerWindow);
            };
        }
        contentHubWindow.Activate();
        AppWindow.Hide();
    }

    internal void OpenContentHubAtStartup() => DispatcherQueue.TryEnqueue(OpenContentHub);

    // Brings the player back only when it is hidden, so playback from the hub does not steal focus from a visible player.
    private void ShowPlayerWindow()
    {
        if (AppWindow.IsVisible) return;
        AppWindow.Show();
        Activate();
    }

    // While the hub is open, closing the player stops playback and hides the window instead, so the shared player stays usable.
    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (contentHubWindow is null) return;
        args.Cancel = true;
        ViewModel.CloseMediaCommand.Execute(null);
        AppWindow.Hide();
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
            ? PlayerSettingsStore.Instance.LoadNowPlayingBackdrop() switch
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
            : !PlayerSettingsStore.Instance.LoadHasSeenWelcome() ? welcomePage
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
        NavButtons.Visibility = (ViewModel.HasMedia || inShellSettingsOpen).ToVisibility();
        OpenMenuButton.Visibility = ViewModel.HasMedia.ToVisibility();
        var underTitleBar = ReferenceEquals(targetPage, playerPage);
        Grid.SetRow(PageHost, underTitleBar ? 0 : 1);
        Grid.SetRowSpan(PageHost, underTitleBar ? 2 : 1);
        if (!ViewModel.IsFullScreen)
            SetTitleBar(PlayerTitleBar);
        PlayerTitleBar.RequestedTheme = ViewModel.HasMedia && (ViewModel.Properties?.IsVideo == true || ViewModel.IsVisualising) ? ElementTheme.Dark : ElementTheme.Default;
        var video = ViewModel.HasMedia && ViewModel.Properties?.IsVideo == true;
        PlayerTitleBar.Title = !ViewModel.HasMedia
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
        caption.ButtonInactiveForegroundColor = hidden ? transparent : (foreground ?? InactiveCaptionForeground());
        caption.ButtonBackgroundColor = transparent;
        caption.ButtonInactiveBackgroundColor = transparent;
        caption.ButtonHoverForegroundColor = hidden ? transparent : null;
        caption.ButtonHoverBackgroundColor = hidden ? transparent : null;
        caption.ButtonPressedForegroundColor = hidden ? transparent : null;
        caption.ButtonPressedBackgroundColor = hidden ? transparent : null;
    }

    private Windows.UI.Color InactiveCaptionForeground()
    {
        return ActualThemeIsLight()
            ? Windows.UI.Color.FromArgb(255, 96, 96, 96)
            : Windows.UI.Color.FromArgb(255, 170, 170, 170);
    }

    private bool ActualThemeIsLight() => WindowLayout.ActualTheme == ElementTheme.Light;

    private void OnWindowActualThemeChanged(FrameworkElement sender, object args) => UpdateTitleBarVisibility();

    private void OnAppThemeChanged(ElementTheme theme) => WindowLayout.RequestedTheme = theme;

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

    private void OnSettingsRequested(object? sender, System.EventArgs args)
    {
        playerPage.HideMenus();
        playerPage.OpenSettingsSidebar();
    }

    private void OnStreamRequested(object? sender, System.EventArgs args) => _ = ErrorDialog.Guard(WindowLayout.XamlRoot, OpenStreamDialogAsync);

    private async Task OpenStreamDialogAsync()
    {
        if (streamDialogOpen) return;
        streamDialogOpen = true;
        StreamDialog.XamlRoot = WindowLayout.XamlRoot;
        playerPage.HideMenus();
        try { await StreamDialog.ShowAsync(ContentDialogPlacement.Popup); }
        catch (InvalidOperationException) { ViewModel.Error = Strings.Get("Ui_Stream_Failed.Text"); }
        finally { streamDialogOpen = false; }
    }

    private async void OnStreamPlayClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            await ErrorDialog.Guard(WindowLayout.XamlRoot, () => ViewModel.OpenStreamCommand.ExecuteAsync(null));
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

    private bool launchResizeAvailable = true;

    private void OnVideoSizeReady(object? sender, VideoSize size)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            var mode = PlayerSettingsStore.Instance.LoadAutoResize();
            if (mode == "never")
                return;
            if (mode == "launch")
            {
                if (!launchResizeAvailable)
                    return;
                launchResizeAvailable = false;
            }
            if (ViewModel.IsFullScreen || AppWindow.Presenter.Kind != AppWindowPresenterKind.Overlapped)
                return;

            var chromeHeight = AppWindow.Size.Height - AppWindow.ClientSize.Height;
            var chromeWidth = AppWindow.Size.Width - AppWindow.ClientSize.Width;
            var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            var maxWidth = work.Width - chromeWidth;
            var maxHeight = work.Height - chromeHeight;

            double scale = Math.Min(1.0, Math.Min((double)maxWidth / size.Width, (double)maxHeight / size.Height));
            int targetWidth = Math.Max(360, (int)Math.Round(size.Width * scale));
            int targetHeight = Math.Max(300, (int)Math.Round(size.Height * scale));

            AppWindow.Resize(new Windows.Graphics.SizeInt32(targetWidth + chromeWidth, targetHeight + chromeHeight));
        });
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        if (AppWindow.Presenter.Kind == AppWindowPresenterKind.Overlapped)
            PlayerSettingsStore.Instance.SaveWindowSize(AppWindow.Size.Width, AppWindow.Size.Height);
        ViewModel.PropertyChanged -= OnPlayerChanged;
        mediaControls?.Dispose();
        playerPage.ControlsRevealedChanged -= OnControlsRevealedChanged;
        ViewModel.FullScreenRequested -= OnFullScreenRequested;
        ViewModel.StreamRequested -= OnStreamRequested;
        ViewModel.SettingsRequested -= OnSettingsRequested;
        ViewModel.VideoSizeReady -= OnVideoSizeReady;
        StreamDialog.Hide();
        AppWindow.Changed -= OnAppWindowChanged;
        captionTimer.Stop();
        playerPage.Dispose();
        ViewModel.Dispose();
    }
}
