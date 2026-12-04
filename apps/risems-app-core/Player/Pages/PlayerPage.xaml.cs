using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Rise.App.Player.Extensions;
using Rise.App.Player.Services;
using Rise.Lyrics;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using Windows.System;

namespace Rise.App.Player;

public sealed partial class PlayerPage : UserControl, IDisposable
{
    // TEMP DIAGNOSTIC: remove with App.ProbeNegativeLayout.
    internal static PlayerPage? DiagnosticInstance { get; private set; }

    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer timer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer hoverTimer;
    private ILyricsActivation? lyricsView;
    private ILyricsView? attachedLyricsProvider;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? panelColumnTimer;
    private const double PanelColumnDefaultWidth = 360;
    private const double PanelColumnMinWidth = 280;
    private const double PanelColumnMinVideoWidth = 420;
    private const double PanelColumnDurationMs = 160;
    private double panelColumnWidth = PanelColumnDefaultWidth;
    private double lastMusicShiftX;
    private double lastMusicShiftY = double.NaN;
    private MediaProperties? lastTrackProps;
    private readonly IntPtr windowHandle;
    private readonly PlayerMenus menus;
    private long lastInteraction = System.Diagnostics.Stopwatch.GetTimestamp();
    private long leftTimestamp;
    private bool seeking;
    private bool keyboardControls;
    private bool touchControls;
    private bool pointerInside;
    private int openFlyouts;
    private bool controlsHiding;
    private Point lastPointer;
    private double lastCompactTargetY = double.NaN;

    private enum GestureMode { None, VerticalVolume, HorizontalSeek }

    // Pointer gestures were previously gated by hub-only settings; they stay off without the hub.
    private const bool GesturesEnabled = false;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer holdSpeedTimer;
    private bool gesturePointerDown;
    private uint gesturePointerId;
    private Windows.Foundation.Point gestureStart;
    private int gestureStartVolume;
    private double gestureStartPosition;
    private GestureMode activeGesture;
    private bool isHoldSpeedActive;
    private double preHoldSpeed = 1.0;

    public PlayerViewModel ViewModel { get; }
    internal bool ControlsRevealed { get; private set; } = true;
    internal event EventHandler? ControlsRevealedChanged;
    internal MenuFlyout OptionsFlyout => menus.Options;
    internal MenuFlyout PlaybackContextFlyout => menus.Context;
    internal Flyout OpenFlyout => OpenFilesFlyout;
    internal void HideMenus() { menus.Hide(); OpenFilesFlyout.Hide(); }
    internal bool CaptionNeedsLightForeground(double width, double height) =>
        VideoView.CaptionNeedsLightForeground(width, height, VideoHoverOverlay.Visibility == Visibility.Visible);
    internal bool TitleNeedsLightForeground(double width, double height) =>
        VideoView.CaptionNeedsLightForeground(width, height, VideoHoverOverlay.Visibility == Visibility.Visible, 0);

    public PlayerPage(PlayerViewModel viewModel, IntPtr owner)
    {
        windowHandle = owner;
        DiagnosticInstance = this;
        ViewModel = viewModel;
        InitializeComponent();
        AttachLyricsView();
        panelColumnWidth = PlayerSettings.LoadSidebarWidth(PanelColumnDefaultWidth);
        menus = new PlayerMenus(viewModel, owner);
        OptionsButton.Flyout = menus.Options;
        TracksButton.Flyout = menus.Tracks;
        ViewModel.AdvancedConsoleRequested += OnAdvancedConsoleRequested;
        ViewModel.AddCustomVisualiserRequested += async (_, _) => await ViewModel.ImportCustomVisualisersAsync(windowHandle);
        ViewModel.AddMpvPluginRequested += async (_, _) => await ViewModel.ImportMpvPluginsAsync(windowHandle);
        ViewModel.CopySnapshotRequested += async (_, _) => await CopySnapshotToClipboardAsync();
        ViewModel.SaveSnapshotRequested += async (_, _) => await SaveSnapshotAsAsync();
        ViewModel.LoadLrcRequested += async (_, _) => await PickAndLoadLrcAsync();
        ViewModel.VisualisationChanging += (_, _) => AnimateVisualiserTransition(fadeOut: true);
        ViewModel.VisualisationChanged += (_, _) => AnimateVisualiserTransition(fadeOut: false);
        ViewModel.PlaybackEnded += OnPlaybackEnded;
        ViewModel.LyricsChanged += (_, _) =>
        {
            AttachLyricsView();
            UpdateTransportLayout();
            UpdateControls();
        };
        UpdatePanelBackgrounds();
        Loaded += (_, _) =>
        {
            UpdatePanelBackgrounds();
            UpdateTransportLayout();
            UpdateControls();
        };
        WindowLayout.ActualThemeChanged += (_, _) => UpdatePanelBackgrounds();
        WindowLayout.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnWindowPointerPressed), true);
        WindowLayout.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(OnWindowPointerMoved), true);
        WindowLayout.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnWindowPointerReleased), true);
        WindowLayout.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler(OnWindowPointerReleased), true);
        WindowLayout.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(OnWindowPointerReleased), true);
        holdSpeedTimer = DispatcherQueue.CreateTimer();
        holdSpeedTimer.Interval = TimeSpan.FromMilliseconds(350);
        holdSpeedTimer.IsRepeating = false;
        holdSpeedTimer.Tick += (_, _) =>
        {
            if (!GesturesEnabled || !gesturePointerDown || activeGesture != GestureMode.None || !ViewModel.HasMedia || !ViewModel.CanUseAdvanced)
                return;
            preHoldSpeed = ViewModel.PlaybackSpeed;
            isHoldSpeedActive = true;
            ViewModel.PlaybackSpeed = 2.0;
            ViewModel.StatusMessage = "2x speed";
        };
        SeekSlider.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnSeekPressed), true);
        SeekSlider.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnSeekReleased), true);
        SeekSlider.PointerCaptureLost += (_, _) => { seeking = false; HideSeekToolTip(); };
        timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(500);
        timer.Tick += (_, _) => { if (!seeking) ViewModel.Refresh(); };
        hoverTimer = DispatcherQueue.CreateTimer();
        hoverTimer.Interval = TimeSpan.FromMilliseconds(100);
        hoverTimer.Tick += (_, _) => UpdateHover();
        ViewModel.PropertyChanged += OnViewModelChanged;
        ViewModel.QueueChanged += (_, _) => RefreshQueueList();
        ViewModel.QueueShuffleChanging += (_, _) => AnimateQueueShuffle();
        RefreshQueueList();
        WindowLayout.SizeChanged += (_, _) => { UpdateTransportLayout(); UpdateVideoBounds(); UpdatePopupSizes(); UpdateMusicNowPlayingShift(); };
        MediaSpace.SizeChanged += (_, _) => UpdateVideoBounds();
        Root.LayoutUpdated += (_, _) => UpdateVideoBounds();
        foreach (var flyout in menus.Flyouts) TrackFlyout(flyout);
        TrackFlyout(VolumeFlyout);
        TrackFlyout(OpenFilesFlyout);
        TrackFlyout(AdvancedConsoleAnchor.Flyout);
        TransportRow.SizeChanged += (_, _) => UpdateTransportLayout();
        Root.SizeChanged += (_, _) => { UpdateTransportLayout(); UpdateMusicNowPlayingShift(); };
        // The toolkit splitter has no drag-complete event, so save when the pointer is released over it.
        PanelSplitter.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => RememberPanelWidth()), handledEventsToo: true);
        PanelSplitter.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => RememberPanelWidth()), handledEventsToo: true);
        UpdateTransportLayout();
        UpdateControls();
    }

    public void AttachRenderer(MpvPlaybackService playback) => VideoView.Attach(playback);

    private void TrackFlyout(Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase flyout)
    {
        flyout.Opened += (_, _) => { openFlyouts++; RecordInteraction(); UpdateControls(); };
        flyout.Closed += (_, _) => { openFlyouts = Math.Max(0, openFlyouts - 1); RecordInteraction(); UpdateHover(); };
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(PlayerViewModel.IsFullScreen))
        {
            RecordInteraction();
            UpdateControls();
        }
        if (args.PropertyName == nameof(PlayerViewModel.HasMedia))
        {
            if (ViewModel.HasMedia) { timer.Start(); hoverTimer.Start(); RecordInteraction(); } else { timer.Stop(); hoverTimer.Stop(); }
            if (!ViewModel.HasMedia) { menus.Hide(); ViewModel.RefreshDiscAvailability(); }
        }
        if (args.PropertyName is nameof(PlayerViewModel.Elapsed) or nameof(PlayerViewModel.Properties) or nameof(PlayerViewModel.CanSeek) or nameof(PlayerViewModel.CanSetVolume) or nameof(PlayerViewModel.CanRepeat) or nameof(PlayerViewModel.CanShuffle) or nameof(PlayerViewModel.CanUseAdvanced) or nameof(PlayerViewModel.CanSetVideoFit) or nameof(PlayerViewModel.HasMedia)) UpdateTransportLayout();
        if (args.PropertyName is nameof(PlayerViewModel.IsImmersive) or nameof(PlayerViewModel.IsVisualising))
        {
            keyboardControls = false;
            touchControls = false;
            if (ViewModel.HasMedia) hoverTimer.Start(); else hoverTimer.Stop();
            Root.RequestedTheme = (ViewModel.Properties?.IsVideo == true || ViewModel.IsVisualising) ? ElementTheme.Dark : ElementTheme.Default;
            Root.RowSpacing = 0;
            ControlsSurface.CornerRadius = new CornerRadius(12);
            PlaybackControls.RowSpacing = 0;
            SeekSlider.Margin = new Thickness(0, 0, 0, 8);
            UpdateTransportLayout();
            UpdatePanelBackgrounds();
            RecordInteraction();
            ControlsSurface.Padding = new Thickness(16);
            UpdateHover();
            UpdateVideoBounds();
        }
        if (args.PropertyName == nameof(PlayerViewModel.ShowQueue))
        {
            if (ViewModel.ShowQueue && ViewModel.HasMedia)
            {
                ShowSidebarPage(QueuePanel);
            }
            else if (QueuePanel.Visibility == Visibility.Visible)
            {
                HideSidebarPage(QueuePanel);
            }
            UpdateControls();
            UpdateMusicNowPlayingShift();
        }
        if (args.PropertyName == nameof(PlayerViewModel.ShowLyrics))
        {
            if (ViewModel.ShowLyrics && ViewModel.IsMusic)
            {
                if (lyricsView == null) AttachLyricsView();
                lyricsView?.SetActive(true);
                ShowSidebarPage(LyricsPanel);
            }
            else
            {
                lyricsView?.SetActive(false);
                HideSidebarPage(LyricsPanel);
            }
            UpdateControls();
            UpdateMusicNowPlayingShift();
        }
        if (args.PropertyName is nameof(PlayerViewModel.HasMedia) or nameof(PlayerViewModel.ShowProperties)
            or nameof(PlayerViewModel.ArtworkVisibility) or nameof(PlayerViewModel.Properties)
            or nameof(PlayerViewModel.UsesDarkVisualiserOverlay)
            or nameof(PlayerViewModel.VisualiserMode) or nameof(PlayerViewModel.IsVisualising)
            or nameof(PlayerViewModel.IsPlaying))
        {
            if (args.PropertyName == nameof(PlayerViewModel.IsPlaying))
            {
                if (ViewModel.IsPlaying) StartWaveformAnimation();
                else StopWaveformAnimation();
            }
            UpdateControls();
            UpdatePanelBackgrounds();
            UpdateMusicNowPlayingShift();
            if (args.PropertyName == nameof(PlayerViewModel.Properties))
                AnimateTrackChange(ViewModel.Properties);
        }
        if (args.PropertyName is nameof(PlayerViewModel.HasPrevious) or nameof(PlayerViewModel.HasNext)
            or nameof(PlayerViewModel.HasMultipleFiles) or nameof(PlayerViewModel.CanShuffle)
            or nameof(PlayerViewModel.CanRepeat) or nameof(PlayerViewModel.CanSeek)
            or nameof(PlayerViewModel.IsMusic) or nameof(PlayerViewModel.CanShowTracks)
            or nameof(PlayerViewModel.CanFullScreen) or nameof(PlayerViewModel.LayoutMode))
        {
            UpdateTransportLayout();
            if (args.PropertyName == nameof(PlayerViewModel.LayoutMode))
            {
                UpdateControls();
                UpdateMusicNowPlayingShift();
            }
        }
    }

    private PlayerLayoutMode? appliedLayout;

    private void ApplyPlayerLayout()
    {
        if (appliedLayout == ViewModel.LayoutMode) return;
        appliedLayout = ViewModel.LayoutMode;

        TransportControls.Children.Clear();
        CenterTransportControls.Children.Clear();
        SecondaryControls.Children.Clear();
        QueueHeaderControls.Children.Clear();

        if (appliedLayout == PlayerLayoutMode.WindowsMediaPlayer)
        {
            LeftTransportColumn.Width = new GridLength(1, GridUnitType.Star);
            CenterTransportColumn.Width = GridLength.Auto;
            RightTransportColumn.Width = new GridLength(1, GridUnitType.Star);
            TransportControls.Visibility = Visibility.Collapsed;
            CenterTransportControls.Visibility = Visibility.Visible;
            SecondaryControls.HorizontalAlignment = HorizontalAlignment.Right;

            foreach (UIElement e in new UIElement[] { ShuffleButton, SkipBackButton, PreviousButton, PlayPauseButton, NextButton, SkipForwardButton, RepeatButton })
                CenterTransportControls.Children.Add(e);
            foreach (UIElement e in new UIElement[] { VolumeButton, LyricsButton, QueueButton, SettingsPanelButton, FullScreenButton, OptionsButton })
                SecondaryControls.Children.Add(e);
        }
        else
        {
            LeftTransportColumn.Width = GridLength.Auto;
            CenterTransportColumn.Width = new GridLength(1, GridUnitType.Star);
            RightTransportColumn.Width = GridLength.Auto;
            TransportControls.Visibility = Visibility.Visible;
            CenterTransportControls.Visibility = Visibility.Collapsed;
            SecondaryControls.HorizontalAlignment = HorizontalAlignment.Left;

            foreach (UIElement e in new UIElement[] { PlayPauseButton, SkipBackButton, PreviousButton, NextButton, SkipForwardButton, TimeInformation })
                TransportControls.Children.Add(e);
            foreach (UIElement e in new UIElement[] { VolumeButton, QueueButton, SettingsPanelButton, LyricsButton, TracksButton, VideoFitButton, FullScreenButton, OptionsButton })
                SecondaryControls.Children.Add(e);
            foreach (UIElement e in new UIElement[] { ShuffleButton, RepeatButton })
                QueueHeaderControls.Children.Add(e);
        }
    }

    private void UpdateTransportLayout()
    {
        ApplyPlayerLayout();
        var isWmp = ViewModel.LayoutMode == PlayerLayoutMode.WindowsMediaPlayer;
        var isVideo = ViewModel.Properties?.IsVideo == true;
        var time = (FrameworkElement)TimeInformation.Children[0];
        time.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        var playerWidth = Root.ActualWidth > 0 ? Root.ActualWidth : WindowLayout.ActualWidth;
        var available = Math.Max(0, playerWidth - Root.Padding.Left - Root.Padding.Right
            - ControlsSurface.Padding.Left - ControlsSurface.Padding.Right);
        var controls = PlayerTransportLayout.Calculate(available, time.DesiredSize.Width, isVideo, isWmp);
        if (isWmp)
        {
            LeftTransportColumn.Width = new GridLength(1, GridUnitType.Star);
            CenterTransportColumn.Width = GridLength.Auto;
            RightTransportColumn.Width = new GridLength(1, GridUnitType.Star);

            double centerW = 60;
            if ((controls & TransportControl.Previous) != 0 && ViewModel.HasPrevious) centerW += 52;
            if ((controls & TransportControl.Next) != 0 && ViewModel.HasNext) centerW += 52;
            if ((controls & TransportControl.Shuffle) != 0 && ViewModel.CanShuffle) centerW += 44;
            if ((controls & TransportControl.Repeat) != 0 && ViewModel.CanRepeat) centerW += 44;
            if ((controls & TransportControl.SkipBack) != 0 && isVideo && ViewModel.CanSeek) centerW += 44;
            if ((controls & TransportControl.SkipForward) != 0 && isVideo && ViewModel.CanSeek) centerW += 44;

            var sideBudget = Math.Max(0, (available - centerW) * 0.5 - 16);
            if (sideBudget < 95)
            {
                WmpTrackInfo.Visibility = Visibility.Collapsed;
                ViewModel.ShowTrackInfoInMenu = true;
            }
            else
            {
                WmpTrackInfo.Visibility = Visibility.Visible;
                WmpTrackInfo.MaxWidth = sideBudget;
                ViewModel.ShowTrackInfoInMenu = false;

                var hasArtist = !string.IsNullOrWhiteSpace(ViewModel.Properties?.Artist);
                var hasAlbum = !string.IsNullOrWhiteSpace(ViewModel.Properties?.Album);
                var showArtist = hasArtist && sideBudget >= 145;
                var showAlbum = hasAlbum && sideBudget >= 210;
                WmpSubInfo.Visibility = ViewModel.IsMusic && (showArtist || showAlbum) ? Visibility.Visible : Visibility.Collapsed;
                WmpArtistText.Visibility = showArtist ? Visibility.Visible : Visibility.Collapsed;
                WmpAlbumText.Visibility = showAlbum ? Visibility.Visible : Visibility.Collapsed;
                WmpDotText.Visibility = showArtist && showAlbum ? Visibility.Visible : Visibility.Collapsed;
            }
        }
        else
        {
            WmpTrackInfo.Visibility = Visibility.Collapsed;
            ViewModel.ShowTrackInfoInMenu = false;
        }
        foreach (var (element, control, isAvailable) in new (UIElement, TransportControl, bool)[]
        {
            (SkipBackButton, TransportControl.SkipBack, ViewModel.CanSeek && (!isWmp || isVideo)),
            (PreviousButton, TransportControl.Previous, isWmp || ViewModel.HasPrevious),
            (NextButton, TransportControl.Next, isWmp || ViewModel.HasNext),
            (SkipForwardButton, TransportControl.SkipForward, ViewModel.CanSeek && (!isWmp || isVideo)),
            (TimeInformation, TransportControl.Time, !isWmp),
            (VolumeButton, TransportControl.Volume, ViewModel.CanSetVolume),
            (RepeatButton, TransportControl.Repeat, true),
            (QueueButton, TransportControl.Queue, ViewModel.HasMultipleFiles),
            (ShuffleButton, TransportControl.Shuffle, true),
            (LyricsButton, TransportControl.Lyrics, ViewModel.CanShowLyrics),
            (TracksButton, TransportControl.Tracks, !isWmp && ViewModel.CanShowTracks),
            (VideoFitButton, TransportControl.Fit, !isWmp && ViewModel.CanSetVideoFit),
            (FullScreenButton, TransportControl.FullScreen, ViewModel.CanFullScreen)
        })
            element.Visibility = (controls & control) != 0 && isAvailable ? Visibility.Visible : Visibility.Collapsed;
        menus.SetVisibleControls(controls);
    }

    private void RecordInteraction() => lastInteraction = System.Diagnostics.Stopwatch.GetTimestamp();

    private void UpdateOmbreTheme()
    {
        var light = WindowLayout.ActualTheme == ElementTheme.Light && ViewModel.Properties?.IsVideo != true && !ViewModel.IsVisualising;
        if (light)
        {
            TopOmbreStart.Color = Windows.UI.Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF);
            TopOmbreEnd.Color = Windows.UI.Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF);
            BottomOmbreStart.Color = Windows.UI.Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF);
            BottomOmbreEnd.Color = Windows.UI.Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF);
        }
        else
        {
            TopOmbreStart.Color = Windows.UI.Color.FromArgb(0x99, 0x00, 0x00, 0x00);
            TopOmbreEnd.Color = Windows.UI.Color.FromArgb(0x00, 0x00, 0x00, 0x00);
            BottomOmbreStart.Color = Windows.UI.Color.FromArgb(0x00, 0x00, 0x00, 0x00);
            BottomOmbreEnd.Color = Windows.UI.Color.FromArgb(0xB8, 0x00, 0x00, 0x00);
        }
    }

    private void UpdatePanelBackgrounds()
    {
        UpdateOmbreTheme();
        ControlsSurface.Background = null;
        MusicNowPlaying.RequestedTheme = ViewModel.UsesDarkVisualiserOverlay ? ElementTheme.Dark : ElementTheme.Default;
        var transparentVis = ViewModel.HasMedia && ViewModel.Properties?.IsVideo != true && ViewModel.EffectiveTransparentVisualiserBackground;
        VideoArea.Background = transparentVis ? null : new SolidColorBrush(Microsoft.UI.Colors.Black);

        var isLightWindow = WindowLayout.ActualTheme == ElementTheme.Light;
        if (isLightWindow)
        {
            VisualiserAcrylicBrush.TintColor = Windows.UI.Color.FromArgb(0xFF, 0xF5, 0xF5, 0xF5);
            VisualiserAcrylicBrush.FallbackColor = Windows.UI.Color.FromArgb(0xB8, 0xF5, 0xF5, 0xF5);
            VisualiserAcrylicBrush.TintOpacity = 0.50;
            VisualiserAcrylicBrush.TintLuminosityOpacity = 0.55;
        }
        else
        {
            VisualiserAcrylicBrush.TintColor = Windows.UI.Color.FromArgb(0xFF, 0x1A, 0x1A, 0x1A);
            VisualiserAcrylicBrush.FallbackColor = Windows.UI.Color.FromArgb(0xB3, 0x1A, 0x1A, 0x1A);
            VisualiserAcrylicBrush.TintOpacity = 0.40;
            VisualiserAcrylicBrush.TintLuminosityOpacity = 0.50;
        }

        var darkCards = !isLightWindow || ViewModel.Properties?.IsVideo == true || (ViewModel.IsVisualising && !transparentVis);
        var cardTint = darkCards ? Windows.UI.Color.FromArgb(0xFF, 0x1F, 0x1F, 0x1F) : Windows.UI.Color.FromArgb(0xFF, 0xF9, 0xF9, 0xF9);
        var cardFallback = darkCards ? Windows.UI.Color.FromArgb(0xCC, 0x1F, 0x1F, 0x1F) : Windows.UI.Color.FromArgb(0xCC, 0xF9, 0xF9, 0xF9);
        var cardTheme = darkCards ? ElementTheme.Dark : ElementTheme.Light;

        QueuePanel.RequestedTheme = cardTheme;

        LyricsPanel.RequestedTheme = cardTheme;
    }

    private void UpdateVideoBounds()
    {
        var margin = new Thickness(0);
        if (!ViewModel.IsImmersive)
        {
            var origin = MediaSpace.TransformToVisual(WindowLayout).TransformPoint(new Windows.Foundation.Point(0, 0));
            margin = new Thickness(Math.Max(0, origin.X), Math.Max(0, origin.Y),
                Math.Max(0, WindowLayout.ActualWidth - origin.X - MediaSpace.ActualWidth),
                Math.Max(0, WindowLayout.ActualHeight - origin.Y - MediaSpace.ActualHeight));
        }
        Grid.SetRow(VideoArea, 0);
        Grid.SetRowSpan(VideoArea, 2);
        if (VideoArea.Margin != margin) VideoArea.Margin = margin;
        var artSize = Math.Clamp(Math.Min(WindowLayout.ActualWidth * 0.34, WindowLayout.ActualHeight * 0.45), 112, 360);
        MusicArtworkFrame.Width = artSize;
        MusicArtworkFrame.Height = artSize;
        MusicArtwork.Width = artSize;
        MusicArtwork.Height = artSize;
        MusicInfoPanel.MaxWidth = Math.Clamp(WindowLayout.ActualWidth - artSize - 104, 140, 560);
        var compactArt = Math.Clamp(Math.Min(WindowLayout.ActualWidth * 0.12, WindowLayout.ActualHeight * 0.16), 56, 128);
        CompactArtworkFrame.Width = compactArt;
        CompactArtworkFrame.Height = compactArt;
        CompactArtwork.Width = compactArt;
        CompactArtwork.Height = compactArt;
        CompactTrackCard.MaxWidth = Math.Max(100, Math.Min(620, WindowLayout.ActualWidth - 40));
    }

    private void UpdateHover()
    {
        // XAML pointer events don't cover native caption buttons or flyout windows.
        if (!GetCursorPos(out var point) || !GetWindowRect(windowHandle, out var rect))
        {
            System.Diagnostics.Debug.WriteLine("Unable to determine window hover state.");
            return;
        }
        var underPointer = WindowFromPoint(point);
        var inside = point.X >= rect.Left && point.X < rect.Right && point.Y >= rect.Top && point.Y < rect.Bottom
            && (underPointer == windowHandle || IsChild(windowHandle, underPointer));
        if (inside)
        {
            leftTimestamp = 0;
            if (!pointerInside || point.X != lastPointer.X || point.Y != lastPointer.Y)
            {
                keyboardControls = false;
                touchControls = false;
                RecordInteraction();
            }
        }
        else if (pointerInside)
        {
            leftTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        }
        lastPointer = point;
        pointerInside = inside;
        UpdateControls();
    }

    // The XamlRoot can be detached while the window is loading or closing, and WinRT throws in that state.
    private object? FocusedElement()
    {
        var root = WindowLayout.XamlRoot;
        if (root == null) return null;
        return FocusManager.GetFocusedElement(root);
    }

    private void UpdateControls()
    {
        var active = System.Diagnostics.Stopwatch.GetElapsedTime(lastInteraction) < TimeSpan.FromSeconds(3);
        var leaving = !pointerInside && leftTimestamp != 0
            && System.Diagnostics.Stopwatch.GetElapsedTime(leftTimestamp) < TimeSpan.FromSeconds(2);
        var keyboardFocus = keyboardControls && FocusedElement() is Control { FocusState: FocusState.Keyboard };
        var reveal = !ViewModel.HasMedia || !ViewModel.IsPlaying || (active && pointerInside) || leaving
            || (active && (keyboardControls || touchControls))
            || keyboardFocus || openFlyouts > 0 || seeking || ViewModel.ShowProperties || ViewModel.IsBusy || ViewModel.Error.Length > 0;
        var visible = ViewModel.HasMedia && reveal;
        if (visible)
        {
            var animate = ControlsSurface.Visibility != Visibility.Visible || controlsHiding;
            controlsHiding = false;
            ControlsSurface.Visibility = Visibility.Visible;
            ControlsSurface.IsHitTestVisible = true;
            if (animate)
            {
                HoverAnimation.SlideIn(ControlsSurface);
                VideoHoverOverlay.Visibility = Visibility.Visible;
                HoverAnimation.FadeIn(VideoHoverOverlay);
            }
            else
            {
                VideoHoverOverlay.Visibility = Visibility.Visible;
            }
        }
        else if (ViewModel.HasMedia && ControlsSurface.Visibility == Visibility.Visible)
        {
            if (!controlsHiding)
            {
                controlsHiding = true;
                ControlsSurface.IsHitTestVisible = false;
                HideSeekToolTip();
                if (VideoHoverOverlay.Visibility == Visibility.Visible)
                {
                    HoverAnimation.FadeOut(VideoHoverOverlay, () =>
                    {
                        if (!controlsHiding) return;
                        VideoHoverOverlay.Visibility = Visibility.Collapsed;
                    });
                }
                HoverAnimation.SlideOut(ControlsSurface, () =>
                {
                    if (!controlsHiding) return;
                    ControlsSurface.Visibility = Visibility.Collapsed;
                    VideoHoverOverlay.Visibility = Visibility.Collapsed;
                    controlsHiding = false;
                });
            }
        }
        else
        {
            controlsHiding = false;
            ControlsSurface.Visibility = Visibility.Collapsed;
            VideoHoverOverlay.Visibility = Visibility.Collapsed;
            HideSeekToolTip();
        }
        if (ViewModel.IsVisualising)
        {
            var isWmp = ViewModel.LayoutMode == PlayerLayoutMode.WindowsMediaPlayer;
            if (isWmp && reveal)
            {
                CompactTrackCard.Visibility = Visibility.Collapsed;
                lastCompactTargetY = double.NaN;
            }
            else
            {
                var firstShow = CompactTrackCard.Visibility != Visibility.Visible;
                CompactTrackCard.Visibility = Visibility.Visible;
                var controlsHeight = ControlsSurface.ActualHeight > 0 ? ControlsSurface.ActualHeight : 116;
                var targetY = reveal ? -(controlsHeight + 12) : 0;
                if (firstShow || double.IsNaN(lastCompactTargetY) || Math.Abs(targetY - lastCompactTargetY) > 0.5)
                {
                    lastCompactTargetY = targetY;
                    HoverAnimation.AnimateY(CompactTrackCard, targetY);
                }
            }
        }
        else
        {
            CompactTrackCard.Visibility = Visibility.Collapsed;
            lastCompactTargetY = double.NaN;
        }
        if (ViewModel.ArtworkVisibility == "Visible")
        {
            var sliderH = SeekSlider.ActualHeight > 0 ? SeekSlider.ActualHeight : 32;
            var musicTargetY = reveal ? -(sliderH * 0.5) : 0;
            if (double.IsNaN(lastMusicShiftY) || Math.Abs(musicTargetY - lastMusicShiftY) > 0.5)
            {
                lastMusicShiftY = musicTargetY;
                HoverAnimation.AnimateY(MusicNowPlaying, musicTargetY, 220);
            }
        }
        else
        {
            lastMusicShiftY = double.NaN;
        }
        if (ControlsRevealed != reveal)
        {
            ControlsRevealed = reveal;
            UpdateDockedPanelChrome(reveal);
            ControlsRevealedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal void HandleKeyDown(KeyRoutedEventArgs args)
    {
        if (FocusedElement() is TextBox) return;
        if (ViewModel.HasMedia)
        {
            keyboardControls = true;
            RecordInteraction();
            UpdateControls();
        }
        if (args.Key == VirtualKey.Tab && ViewModel.HasMedia && FocusedElement() is not Control)
        {
            PlayPauseButton.Focus(FocusState.Keyboard);
            args.Handled = true;
            return;
        }
        if (!ViewModel.HasMedia) return;
        var focused = FocusedElement();
        switch (args.Key)
        {
            case VirtualKey.Space when focused is not Button and not Microsoft.UI.Xaml.Controls.Primitives.ToggleButton:
            case VirtualKey.K:
                ViewModel.TogglePauseCommand.Execute(null);
                args.Handled = true;
                break;
            case VirtualKey.Left when focused is not Slider:
                ViewModel.Seek(ViewModel.Position - 5000);
                args.Handled = true;
                break;
            case VirtualKey.Right when focused is not Slider:
                ViewModel.Seek(ViewModel.Position + 5000);
                args.Handled = true;
                break;
            case VirtualKey.J:
                ViewModel.SeekBackCommand.Execute(null);
                args.Handled = true;
                break;
            case VirtualKey.L:
                ViewModel.SeekForwardCommand.Execute(null);
                args.Handled = true;
                break;
            case VirtualKey.Up when focused is not Slider:
                ViewModel.Volume = Math.Clamp(ViewModel.Volume + 5, 0, 100);
                args.Handled = true;
                break;
            case VirtualKey.Down when focused is not Slider:
                ViewModel.Volume = Math.Clamp(ViewModel.Volume - 5, 0, 100);
                args.Handled = true;
                break;
            case VirtualKey.M:
                ViewModel.ToggleMuteCommand.Execute(null);
                args.Handled = true;
                break;
            case VirtualKey.Q:
                ViewModel.ToggleQueueCommand.Execute(null);
                args.Handled = true;
                break;
            case VirtualKey.S when ViewModel.Properties?.IsVideo == true:
                ViewModel.SaveSnapshotAsCommand.Execute(null);
                args.Handled = true;
                break;
        }
    }

    private void OnOpenFilesFlyoutOpening(object? sender, object args) => ViewModel.RefreshDiscAvailability();

    internal async System.Threading.Tasks.Task ShowWaitForDiscDialogAsync(bool dvd, XamlRoot? xamlRoot)
    {
        xamlRoot ??= XamlRoot;
        if (xamlRoot == null) return;

        var ring = new ProgressRing { Width = 22, Height = 22, IsActive = true };
        var label = new TextBlock
        {
            Text = dvd
                ? Strings.Get("Dvd_Insert_Body.Text")
                : Strings.Get("Cd_Insert_Body.Text"),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            Children = { ring, label }
        };

        var dialog = new ContentDialog
        {
            Title = dvd ? Strings.Get("Dvd_Insert_Title.Text") : Strings.Get("Cd_Insert_Title.Text"),
            Content = content,
            CloseButtonText = Strings.Get("Ui_Cancel.Text"),
            XamlRoot = xamlRoot
        };

        string? detectedDrive = null;
        bool polling = false;
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(800);
        timer.Tick += async (_, _) =>
        {
            if (polling) return;
            polling = true;
            try
            {
                var found = await System.Threading.Tasks.Task.Run(() => DiscHelper.FindReadyDrive(dvd)?.Name);
                if (!string.IsNullOrEmpty(found))
                {
                    detectedDrive = found;
                    timer.Stop();
                    dialog.Hide();
                }
            }
            catch { }
            finally { polling = false; }
        };
        timer.Start();

        try { await dialog.ShowAsync(); }
        finally { timer.Stop(); }

        if (!string.IsNullOrEmpty(detectedDrive))
            await ViewModel.PlayDiscDriveAsync(dvd, detectedDrive);
    }

    private void OnOpenFlyoutItemClick(object sender, RoutedEventArgs args) => OpenFilesFlyout.Hide();

    private void OnQueueItemClick(object sender, ItemClickEventArgs args)
    {
        if (args.ClickedItem is QueueItem item) ViewModel.PlayQueueItemCommand.Execute(item);
    }

    private bool queueAlbumTabSelected;

    private void OnQueueTabsSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        queueAlbumTabSelected = QueueTabs.SelectedIndex == 1;
        RefreshQueueList();
    }

    private void RefreshQueueList()
    {
        if (QueueList == null || QueueEmptyText == null) return;
        QueueList.ItemsSource = queueAlbumTabSelected ? ViewModel.QueueAlbumItems : ViewModel.QueueItems;
        QueueEmptyText.Visibility = queueAlbumTabSelected && ViewModel.QueueAlbumItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (pendingQueueShuffleAnimation)
        {
            pendingQueueShuffleAnimation = false;
            AnimateQueueIn();
        }
    }

    private bool pendingQueueShuffleAnimation;

    private void AnimateQueueShuffle()
    {
        if (QueuePanel.Visibility != Visibility.Visible || QueueList == null)
        {
            pendingQueueShuffleAnimation = false;
            return;
        }
        pendingQueueShuffleAnimation = true;
        RunQueueListAnimation(0, 1, 0, 12, TimeSpan.FromMilliseconds(120));
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(120);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            RefreshQueueList();
        };
        timer.Start();
    }

    private void AnimateQueueIn()
    {
        RunQueueListAnimation(0, 1, -12, 0, TimeSpan.FromMilliseconds(160));
    }

    private void RunQueueListAnimation(double fromOpacity, double toOpacity, double fromY, double toY, TimeSpan duration)
    {
        if (QueueList == null) return;
        if (QueueList.RenderTransform is not TranslateTransform translate)
        {
            translate = new TranslateTransform();
            QueueList.RenderTransform = translate;
        }
        var storyboard = new Storyboard();
        var opacity = new DoubleAnimation { From = fromOpacity, To = toOpacity, Duration = duration, EnableDependentAnimation = true };
        Storyboard.SetTarget(opacity, QueueList);
        Storyboard.SetTargetProperty(opacity, "Opacity");
        var slide = new DoubleAnimation { From = fromY, To = toY, Duration = duration, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
        Storyboard.SetTarget(slide, translate);
        Storyboard.SetTargetProperty(slide, "Y");
        storyboard.Children.Add(opacity);
        storyboard.Children.Add(slide);
        storyboard.Begin();
    }

    private void OnRemoveQueueItemClick(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { Tag: QueueItem item }) ViewModel.RemoveQueueItemCommand.Execute(item);
    }

    private void OnQueuePlayPauseClick(object sender, RoutedEventArgs args)
    {
        if (ViewModel.TogglePauseCommand.CanExecute(null)) ViewModel.TogglePauseCommand.Execute(null);
    }

    private void OnQueueRowPointerEntered(object sender, PointerRoutedEventArgs args)
    {
        if (sender is Border row) SetQueueRowHovered(row, true);
    }

    private void OnQueueRowPointerExited(object sender, PointerRoutedEventArgs args)
    {
        if (sender is Border row) SetQueueRowHovered(row, false);
    }

    private void SetQueueRowHovered(Border row, bool hovered)
    {
        var isCurrent = row.DataContext is QueueItem { IsCurrent: true };
        var showPlayPause = hovered && isCurrent;
        var host = FindDescendant<Grid>(row, g => g.Name == "WaveformHost");
        if (host is not null)
        {
            var bars = host.Children.OfType<Rectangle>().ToList();
            foreach (var bar in bars) bar.Visibility = showPlayPause ? Visibility.Collapsed : Visibility.Visible;
            if (FindDescendant<Button>(host, b => b.Name == "QueuePlayPauseButton") is { } button)
            {
                button.Visibility = showPlayPause ? Visibility.Visible : Visibility.Collapsed;
                if (FindDescendant<FontIcon>(button, i => i.Name == "QueuePlayPauseIcon") is { } icon)
                {
                    icon.Glyph = ViewModel.PlayPauseGlyph;
                    icon.FontSize = hovered ? 18 : 16;
                }
                button.Width = 40;
                button.Height = 40;
            }
        }
        if (FindDescendant<Button>(row, b => b.Name == "QueueRemoveButton") is { } remove) remove.Opacity = hovered ? 1 : 0;
    }

    private readonly DispatcherTimer waveformTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private double wavePhase;

    private void StartWaveformAnimation()
    {
        if (waveformTimer.IsEnabled) return;
        waveformTimer.Tick += OnWaveformTick;
        waveformTimer.Start();
    }

    private void StopWaveformAnimation()
    {
        waveformTimer.Stop();
    }

    private void OnWaveformTick(object? sender, object args)
    {
        wavePhase += 0.9;
        var scales = new[]
        {
            0.45 + 0.4 * Math.Abs(Math.Sin(wavePhase)),
            0.45 + 0.4 * Math.Abs(Math.Sin(wavePhase + 1.3)),
            0.45 + 0.4 * Math.Abs(Math.Sin(wavePhase + 2.6)),
        };
        foreach (var item in QueueList.Items)
        {
            if (QueueList.ContainerFromItem(item) is not ListViewItem container) continue;
            var host = FindDescendant<Grid>(container, g => g.Name == "WaveformHost");
            if (host is null) continue;
            var bars = host.Children.OfType<Rectangle>().ToList();
            for (var i = 0; i < bars.Count && i < scales.Length; i++)
            {
                if (bars[i].RenderTransform is ScaleTransform scale) scale.ScaleY = scales[i];
            }
        }
    }

    private void OnPlayPauseHoverChanged(object sender, PointerRoutedEventArgs args)
    {
        if (sender is not Button button) return;
        if (button.RenderTransform is not ScaleTransform scale) return;
        var target = button.IsPointerOver ? 1.12 : 1.0;
        var ease = new Microsoft.UI.Xaml.Media.Animation.ElasticEase { EasingMode = Microsoft.UI.Xaml.Media.Animation.EasingMode.EaseOut, Oscillations = 2, Springiness = 6 };
        var duration = new Microsoft.UI.Xaml.Duration(TimeSpan.FromMilliseconds(600));
        var storyboard = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
        foreach (var property in new[] { "ScaleX", "ScaleY" })
        {
            var anim = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimation { To = target, Duration = duration, EasingFunction = ease };
            Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(anim, scale);
            Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(anim, property);
            storyboard.Children.Add(anim);
        }
        storyboard.Begin();
    }

    private static T? FindDescendant<T>(DependencyObject root, Func<T, bool> predicate) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed && predicate(typed)) return typed;
            var found = FindDescendant(child, predicate);
            if (found is not null) return found;
        }
        return null;
    }

    private void UpdatePopupSizes()
    {
        var console = (ScrollViewer)((Flyout)AdvancedConsoleAnchor.Flyout).Content;
        console.Width = Math.Clamp(WindowLayout.ActualWidth - 64, 200, 440);
        console.MaxHeight = Math.Clamp(WindowLayout.ActualHeight - 96, 120, 480);
    }

    private void OnPlaybackEnded(object? sender, EventArgs args)
    {
        touchControls = true;
        RecordInteraction();
        UpdateControls();
    }

    private void OnAdvancedConsoleRequested(object? sender, EventArgs args)
    {
        menus.Hide();
        UpdatePopupSizes();
        AdvancedConsoleAnchor.Flyout.ShowAt(OptionsButton);
    }

    private void OnVideoRightTapped(object sender, RightTappedRoutedEventArgs args)
    {
        if (!ViewModel.HasMedia || args.OriginalSource is TextBox) return;
        menus.Context.ShowAt(WindowLayout, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions
        {
            Position = args.GetPosition(WindowLayout)
        });
        args.Handled = true;
    }

    private static bool IsInteractiveGestureSource(object? source)
    {
        var cur = source as DependencyObject;
        while (cur != null)
        {
            if (cur is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase
                or Microsoft.UI.Xaml.Controls.Primitives.RangeBase
                or ComboBox
                or TextBox
                or ListViewBase)
            {
                return true;
            }
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    private void OnWindowPointerPressed(object sender, PointerRoutedEventArgs args)
    {
        RecordInteraction();
        if (ViewModel.HasMedia && args.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Mouse)
        {
            touchControls = true;
            UpdateControls();
        }

        if (!ViewModel.HasMedia || IsInteractiveGestureSource(args.OriginalSource))
            return;

        var pt = args.GetCurrentPoint(WindowLayout);
        if (args.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse && !pt.Properties.IsLeftButtonPressed)
            return;

        gesturePointerDown = true;
        gesturePointerId = args.Pointer.PointerId;
        gestureStart = pt.Position;
        gestureStartVolume = ViewModel.Volume;
        gestureStartPosition = ViewModel.Position;
        activeGesture = GestureMode.None;
        isHoldSpeedActive = false;
        holdSpeedTimer.Stop();
        holdSpeedTimer.Start();
    }

    private void OnWindowPointerMoved(object sender, PointerRoutedEventArgs args)
    {
        if (!gesturePointerDown || args.Pointer.PointerId != gesturePointerId || !ViewModel.HasMedia)
            return;

        var pos = args.GetCurrentPoint(WindowLayout).Position;
        double dx = pos.X - gestureStart.X;
        double dy = pos.Y - gestureStart.Y;

        if (activeGesture == GestureMode.VerticalVolume)
        {
            int deltaVol = (int)Math.Round(-dy * 0.4);
            ViewModel.Volume = Math.Clamp(gestureStartVolume + deltaVol, 0, 100);
            ViewModel.StatusMessage = Strings.Format("Status_Volume.Text", ViewModel.Volume);
        }
        else if (activeGesture == GestureMode.HorizontalSeek)
        {
            double targetMs = Math.Clamp(gestureStartPosition + dx * 200.0, 0, ViewModel.Duration);
            ViewModel.Seek(targetMs);
            ViewModel.StatusMessage = Strings.Format("Status_Seek.Text", TimeSpan.FromMilliseconds(targetMs).ToString("m\\:ss"));
        }
    }

    private void OnWindowPointerReleased(object sender, PointerRoutedEventArgs args)
    {
        if (!gesturePointerDown || args.Pointer.PointerId != gesturePointerId)
            return;

        gesturePointerDown = false;
        holdSpeedTimer.Stop();
        if (isHoldSpeedActive)
        {
            ViewModel.PlaybackSpeed = preHoldSpeed;
            isHoldSpeedActive = false;
            ViewModel.StatusMessage = "";
        }
        if (activeGesture != GestureMode.None)
        {
            activeGesture = GestureMode.None;
            ViewModel.StatusMessage = "";
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern bool IsChild(IntPtr parent, IntPtr child);

    private void OnSeekPressed(object sender, PointerRoutedEventArgs args)
    {
        seeking = true;
        UpdateSeekToolTip(args.GetCurrentPoint(SeekSlider).Position.X, SeekSlider.Value);
    }

    private void OnSeekReleased(object sender, PointerRoutedEventArgs args)
    {
        ViewModel.Seek(SeekSlider.Value);
        seeking = false;
        HideSeekToolTip();
    }

    private void OnSeekPointerEntered(object sender, PointerRoutedEventArgs args) =>
        UpdateSeekToolTipFromPointer(args.GetCurrentPoint(SeekSlider).Position.X);

    private void OnSeekPointerMoved(object sender, PointerRoutedEventArgs args) =>
        UpdateSeekToolTipFromPointer(args.GetCurrentPoint(SeekSlider).Position.X);

    private void OnSeekPointerExited(object sender, PointerRoutedEventArgs args)
    {
        if (!seeking) HideSeekToolTip();
    }

    private void OnSeekValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs args)
    {
        if (!seeking) return;
        var ratio = SeekSlider.Maximum > 0 ? Math.Clamp(args.NewValue / SeekSlider.Maximum, 0, 1) : 0;
        var x = 10 + ratio * Math.Max(0, SeekSlider.ActualWidth - 20);
        UpdateSeekToolTip(x, args.NewValue);
    }

    private void UpdateSeekToolTipFromPointer(double pointerX)
    {
        if (!ViewModel.HasMedia || !ViewModel.CanSeek || ViewModel.Duration <= 0 || SeekSlider.ActualWidth <= 0)
        {
            HideSeekToolTip();
            return;
        }
        var ratio = Math.Clamp((pointerX - 10) / Math.Max(1, SeekSlider.ActualWidth - 20), 0, 1);
        var ms = ratio * ViewModel.Duration;
        UpdateSeekToolTip(pointerX, ms);
    }

    private void UpdateSeekToolTip(double sliderX, double milliseconds)
    {
        if (!ViewModel.HasMedia || !ViewModel.CanSeek || ViewModel.Duration <= 0 || SeekSlider.ActualWidth <= 0)
        {
            HideSeekToolTip();
            return;
        }
        SeekToolTipText.Text = PlayerViewModel.FormatTime((long)Math.Round(milliseconds));
        SeekToolTip.Visibility = Visibility.Visible;
        SeekToolTip.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        var origin = SeekSlider.TransformToVisual(WindowLayout).TransformPoint(new Windows.Foundation.Point(0, 0));
        var tipWidth = SeekToolTip.DesiredSize.Width;
        var tipHeight = SeekToolTip.DesiredSize.Height;
        var left = Math.Clamp(origin.X + sliderX - tipWidth / 2, 8, Math.Max(8, WindowLayout.ActualWidth - tipWidth - 8));
        var top = Math.Max(8, origin.Y - tipHeight - 6);
        Canvas.SetLeft(SeekToolTip, left);
        Canvas.SetTop(SeekToolTip, top);
    }

    private void HideSeekToolTip() => SeekToolTip.Visibility = Visibility.Collapsed;

    private void OnSeekKeyUp(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key is VirtualKey.Left or VirtualKey.Right or VirtualKey.Home or VirtualKey.End
            or VirtualKey.PageUp or VirtualKey.PageDown) ViewModel.Seek(SeekSlider.Value);
    }

    private void AnimateTrackChange(MediaProperties? next)
    {
        if (next == null) { lastTrackProps = null; return; }
        var prev = lastTrackProps;
        lastTrackProps = next;
        if (prev == null || string.Equals(prev.Path, next.Path, StringComparison.OrdinalIgnoreCase)) return;

        var offset = ViewModel.LastNavigationDirection >= 0 ? 28.0 : -28.0;
        var sameArt = prev.AlbumArt != null && next.AlbumArt != null && prev.AlbumArt.SequenceEqual(next.AlbumArt);
        var sameAlbum = string.Equals(prev.Album, next.Album, StringComparison.OrdinalIgnoreCase);
        var sameArtist = string.Equals(prev.Artist, next.Artist, StringComparison.OrdinalIgnoreCase);

        SlideInTrackPart(TrackTitle, offset);
        if (!sameArt) SlideInTrackPart(MusicArtworkFrame, offset);
        if (!sameAlbum) SlideInTrackPart(TrackAlbum, offset);
        if (!sameArtist) SlideInTrackPart(TrackArtist, offset);
    }

    private static void SlideInTrackPart(UIElement element, double fromX)
    {
        var transform = element.RenderTransform as TranslateTransform ?? new TranslateTransform();
        element.RenderTransform = transform;
        transform.X = fromX;
        element.Opacity = 0;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(240));
        var sb = new Storyboard();

        var tx = new DoubleAnimation { From = fromX, To = 0, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(tx, transform);
        Storyboard.SetTargetProperty(tx, "X");
        sb.Children.Add(tx);

        var op = new DoubleAnimation { From = 0, To = 1, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(op, element);
        Storyboard.SetTargetProperty(op, "Opacity");
        sb.Children.Add(op);

        sb.Begin();
    }

    private void AnimateVisualiserTransition(bool fadeOut)
    {
        var ease = new CubicEase { EasingMode = fadeOut ? EasingMode.EaseIn : EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(fadeOut ? 150 : 220));
        var sb = new Storyboard();

        void AddZoomFade(UIElement target, DependencyObject scaleTarget, double toOpacity, double toScale)
        {
            var op = new DoubleAnimation { To = toOpacity, Duration = duration, EasingFunction = ease };
            Storyboard.SetTarget(op, target);
            Storyboard.SetTargetProperty(op, "Opacity");
            sb.Children.Add(op);

            var sx = new DoubleAnimation { To = toScale, Duration = duration, EasingFunction = ease };
            Storyboard.SetTarget(sx, scaleTarget);
            Storyboard.SetTargetProperty(sx, "ScaleX");
            sb.Children.Add(sx);

            var sy = new DoubleAnimation { To = toScale, Duration = duration, EasingFunction = ease };
            Storyboard.SetTarget(sy, scaleTarget);
            Storyboard.SetTargetProperty(sy, "ScaleY");
            sb.Children.Add(sy);
        }

        if (fadeOut)
        {
            if (MusicNowPlaying.Visibility == Visibility.Visible && ViewModel.VisualiserMode)
                AddZoomFade(MusicNowPlaying, MusicNowPlayingTransform, 0.0, 0.90);
            if (VideoArea.Visibility == Visibility.Visible)
                AddZoomFade(VideoArea, VideoAreaScale, 0.0, 0.94);
        }
        else
        {
            if (MusicNowPlaying.Visibility == Visibility.Visible)
            {
                AddZoomFade(MusicNowPlaying, MusicNowPlayingTransform, 1.0, 1.0);
                VideoArea.Opacity = 1.0;
                VideoAreaScale.ScaleX = 1.0;
                VideoAreaScale.ScaleY = 1.0;
            }
            if (VideoArea.Visibility == Visibility.Visible)
            {
                AddZoomFade(VideoArea, VideoAreaScale, 1.0, 1.0);
                MusicNowPlaying.Opacity = 1.0;
                MusicNowPlayingTransform.ScaleX = 1.0;
                MusicNowPlayingTransform.ScaleY = 1.0;
            }
        }

        sb.Begin();
    }

    private void UpdateMusicNowPlayingShift()
    {
        if (ViewModel.ArtworkVisibility != "Visible")
        {
            ToolTipService.SetToolTip(MusicArtworkFrame, null);
            if (Math.Abs(lastMusicShiftX) > 0.5)
            {
                lastMusicShiftX = 0;
                HoverAnimation.AnimateX(MusicNowPlaying, 0, 220);
            }
            return;
        }

        double rightReserved = 0;
        var winW = Root.ActualWidth > 0 ? Root.ActualWidth : (WindowLayout.ActualWidth > 0 ? WindowLayout.ActualWidth : 1000);
        var winH = WindowLayout.ActualHeight > 0 ? WindowLayout.ActualHeight : 700;
        var leftAreaWidth = Math.Max(96, winW - rightReserved - 48);
        var controlsH = ControlsSurface.Visibility == Visibility.Visible
            ? (ControlsSurface.ActualHeight > 0 ? ControlsSurface.ActualHeight : 116)
            : 24;
        var availableH = Math.Max(96, winH - controlsH - 64);

        if (ViewModel.LayoutMode == PlayerLayoutMode.WindowsMediaPlayer)
        {
            var artSize = Math.Clamp(Math.Min(leftAreaWidth, availableH), 110, 320);
            MusicArtworkFrame.Width = artSize;
            MusicArtworkFrame.Height = artSize;
            MusicArtwork.Width = artSize;
            MusicArtwork.Height = artSize;
            MusicInfoPanel.Visibility = Visibility.Collapsed;
            MusicNowPlaying.ColumnSpacing = 0;
            MusicNowPlaying.RowSpacing = 0;
            ToolTipService.SetToolTip(MusicArtworkFrame, null);
            const double wmpTargetX = 0;
            if (Math.Abs(wmpTargetX - lastMusicShiftX) > 0.5)
            {
                lastMusicShiftX = wmpTargetX;
                HoverAnimation.AnimateX(MusicNowPlaying, wmpTargetX, 260);
            }
            return;
        }

        // Measure natural info size dynamically instead of relying on fixed width breakpoints
        MusicInfoPanel.Visibility = Visibility.Visible;
        MusicInfoPanel.MaxWidth = 520;
        MusicInfoPanel.Measure(new Windows.Foundation.Size(double.PositiveInfinity, availableH));
        var naturalInfoW = MusicInfoPanel.DesiredSize.Width;

        var minSideArt = 130.0;
        var desiredSideInfo = Math.Min(Math.Max(naturalInfoW, 140), Math.Max(140, leftAreaWidth * 0.52));
        var canSideBySide = leftAreaWidth >= minSideArt + 24 + desiredSideInfo && availableH >= 150;

        if (canSideBySide)
        {
            var artSize = Math.Clamp(Math.Min(leftAreaWidth - desiredSideInfo - 24, availableH * 0.72), minSideArt, 320);
            MusicArtworkFrame.Width = artSize;
            MusicArtworkFrame.Height = artSize;
            MusicArtwork.Width = artSize;
            MusicArtwork.Height = artSize;

            Grid.SetRow(MusicInfoPanel, 0);
            Grid.SetColumn(MusicInfoPanel, 1);
            MusicNowPlaying.ColumnSpacing = 24;
            MusicNowPlaying.RowSpacing = 0;
            MusicInfoPanel.HorizontalAlignment = HorizontalAlignment.Left;
            MusicInfoPanel.MaxWidth = Math.Max(120, leftAreaWidth - artSize - 24);
            TrackTitle.TextAlignment = TextAlignment.Left;
            TrackAlbum.TextAlignment = TextAlignment.Left;
            TrackArtist.TextAlignment = TextAlignment.Left;
            ToolTipService.SetToolTip(MusicArtworkFrame, null);
        }
        else
        {
            MusicInfoPanel.MaxWidth = leftAreaWidth;
            MusicInfoPanel.Measure(new Windows.Foundation.Size(leftAreaWidth, availableH));
            var stackedInfoH = MusicInfoPanel.DesiredSize.Height;
            var remainingForArtH = availableH - stackedInfoH - 14;

            if (remainingForArtH >= 100 && leftAreaWidth >= 140)
            {
                var artSize = Math.Clamp(Math.Min(leftAreaWidth, remainingForArtH), 100, 260);
                MusicArtworkFrame.Width = artSize;
                MusicArtworkFrame.Height = artSize;
                MusicArtwork.Width = artSize;
                MusicArtwork.Height = artSize;

                Grid.SetRow(MusicInfoPanel, 1);
                Grid.SetColumn(MusicInfoPanel, 0);
                MusicNowPlaying.ColumnSpacing = 0;
                MusicNowPlaying.RowSpacing = 14;
                MusicInfoPanel.HorizontalAlignment = HorizontalAlignment.Center;
                TrackTitle.TextAlignment = TextAlignment.Center;
                TrackAlbum.TextAlignment = TextAlignment.Center;
                TrackArtist.TextAlignment = TextAlignment.Center;
                ToolTipService.SetToolTip(MusicArtworkFrame, null);
            }
            else
            {
                var artSize = Math.Clamp(Math.Min(leftAreaWidth, availableH), 80, 260);
                MusicArtworkFrame.Width = artSize;
                MusicArtworkFrame.Height = artSize;
                MusicArtwork.Width = artSize;
                MusicArtwork.Height = artSize;

                MusicInfoPanel.Visibility = Visibility.Collapsed;
                var props = ViewModel.Properties;
                var tip = props == null ? null : string.Join("\n", new[] { props.Title, props.Album, props.Artist }.Where(s => !string.IsNullOrWhiteSpace(s)));
                ToolTipService.SetToolTip(MusicArtworkFrame, string.IsNullOrWhiteSpace(tip) ? null : tip);
            }
        }

        const double targetX = 0;
        if (Math.Abs(targetX - lastMusicShiftX) > 0.5)
        {
            lastMusicShiftX = targetX;
            HoverAnimation.AnimateX(MusicNowPlaying, targetX, 260);
        }
    }

    private async System.Threading.Tasks.Task CopySnapshotToClipboardAsync()
    {
        try
        {
            var temp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"rise_snap_{Guid.NewGuid():N}.png");
            if (!ViewModel.CaptureSnapshotToFile(temp, "png")) return;
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(temp);
            var pkg = new Windows.ApplicationModel.DataTransfer.DataPackage();
            pkg.SetBitmap(Windows.Storage.Streams.RandomAccessStreamReference.CreateFromFile(file));
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(pkg);
            Windows.ApplicationModel.DataTransfer.Clipboard.Flush();
            ViewModel.StatusMessage = Strings.Get("Ui_Snapshot_Copied.Text");
        }
        catch (Exception ex) { ViewModel.Error = ex.Message; }
    }

    private async System.Threading.Tasks.Task SaveSnapshotAsAsync()
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileSavePicker
            {
                SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary,
                SuggestedFileName = $"{ViewModel.Properties?.Title ?? "Snapshot"} {DateTime.Now:yyyyMMdd_HHmmss}"
            };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, windowHandle);
            picker.FileTypeChoices.Add("PNG Image (Lossless)", new[] { ".png" });
            picker.FileTypeChoices.Add("JPEG Image", new[] { ".jpg" });
            picker.FileTypeChoices.Add("WebP Image", new[] { ".webp" });
            var file = await picker.PickSaveFileAsync();
            if (file == null) return;
            var fmt = System.IO.Path.GetExtension(file.Path).TrimStart('.').ToLowerInvariant();
            if (fmt is not ("png" or "jpg" or "webp")) fmt = "png";
            if (ViewModel.CaptureSnapshotToFile(file.Path, fmt))
                ViewModel.StatusMessage = Strings.Format("Ui_Snapshot_Saved.Text", file.Path);
        }
        catch (Exception ex) { ViewModel.Error = ex.Message; }
    }

    private async System.Threading.Tasks.Task PickAndLoadLrcAsync()
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.MusicLibrary };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, windowHandle);
            picker.FileTypeFilter.Add(".lrc");
            picker.FileTypeFilter.Add(".elrc");
            var file = await picker.PickSingleFileAsync();
            if (file == null) return;
            var content = await System.IO.File.ReadAllTextAsync(file.Path);
            ViewModel.SetLyrics(LyricFileLoader.ParseSynced(content));
        }
        catch (Exception ex) { ViewModel.Error = ex.Message; }
    }

    private void OnLyricsButtonClick(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.IsMusic) return;
        if (!ViewModel.ShowLyrics) HideSettingsPanel();
        ViewModel.ToggleLyricsCommand.Execute(null);
    }

    internal bool ShowSettingsPanel { get; private set; }

    internal void OpenSettingsSidebar()
    {
        if (ShowSettingsPanel) return;
        ShowSettingsPanelExclusive();
    }

    private void OnSettingsPanelButtonClick(object sender, RoutedEventArgs e)
    {
        if (ShowSettingsPanel) { HideSettingsPanel(); return; }
        ShowSettingsPanelExclusive();
    }

    // Queue and lyrics share the sidebar with settings, so close them first.
    private void ShowSettingsPanelExclusive()
    {
        if (ViewModel.ShowQueue) ViewModel.ToggleQueueCommand.Execute(null);
        if (ViewModel.ShowLyrics) ViewModel.ToggleLyricsCommand.Execute(null);
        ShowSettingsPanelContent();
    }

    private void ShowSettingsPanelContent()
    {
        ShowSettingsPanel = true;
        settingsPanelView ??= new SettingsView(ViewModel, theme => RequestedTheme = theme, compactSidebar: true);
        if (!SettingsPanel.Children.Contains(settingsPanelView)) SettingsPanel.Children.Add(settingsPanelView);
        ShowSidebarPage(SettingsPanel);
        SettingsPanelButton.IsChecked = true;
    }

    private void HideSettingsPanel()
    {
        if (!ShowSettingsPanel) return;
        ShowSettingsPanel = false;
        SettingsPanelButton.IsChecked = false;
        HideSidebarPage(SettingsPanel);
    }

    private SettingsView? settingsPanelView;

    private FrameworkElement? activeSidebarPage;

    // Only one page is shown at a time; the host slides in and out as a unit.
    private void ShowSidebarPage(FrameworkElement page)
    {
        if (activeSidebarPage != null && activeSidebarPage != page) activeSidebarPage.Visibility = Visibility.Collapsed;
        if (page == QueuePanel || page == LyricsPanel) HideSettingsPanel();
        activeSidebarPage = page;
        page.Visibility = Visibility.Visible;
        SidebarHost.Visibility = Visibility.Visible;
        SidebarHost.Margin = PinnedLyricsMargin(ControlsRevealed);
        HoverAnimation.SlideInX(SidebarHost);
        AnimatePanelColumn(open: true);
        UpdateMusicNowPlayingShift();
    }

    private void HideSidebarPage(FrameworkElement page)
    {
        // Another page took over the host, so it must stay on screen. Sliding it out here would hide the new page.
        var wasActive = activeSidebarPage == page;
        if (wasActive) activeSidebarPage = null;
        page.Visibility = Visibility.Collapsed;
        if (!wasActive && activeSidebarPage != null) return;
        HoverAnimation.SlideOutX(SidebarHost, () => { if (activeSidebarPage == null) SidebarHost.Visibility = Visibility.Collapsed; });
        AnimatePanelColumn(open: ViewModel.ShowQueue && ViewModel.HasMedia || ViewModel.ShowLyrics && ViewModel.IsMusic);
        UpdateMusicNowPlayingShift();
    }

    // The window bounds the sidebar so the video keeps a usable minimum width.
    private double ClampPanelWidth(double width)
    {
        var windowWidth = WindowLayout.ActualWidth > 0 ? WindowLayout.ActualWidth : Root.ActualWidth;
        var max = Math.Max(PanelColumnMinWidth, Math.Min(720, windowWidth - PanelColumnMinVideoWidth));
        return Math.Clamp(width, PanelColumnMinWidth, max);
    }

    // Touch decides whether the grabber is shown, so mouse-only users never see it.
    private static bool IsTouchPresent()
    {
        try { return new Windows.Devices.Input.TouchCapabilities().TouchPresent > 0; }
        catch { return false; }
    }

    private void RememberPanelWidth()
    {
        if (PanelColumn.Width.Value <= PanelColumnMinWidth) return;
        panelColumnWidth = ClampPanelWidth(PanelColumn.Width.Value);
        PlayerSettings.SaveSidebarWidth(panelColumnWidth);
    }

    // GridLength is not storyboard-animatable, so the column width is stepped per tick on the UI thread.
    private void AnimatePanelColumn(bool open)
    {
        if (!open) RememberPanelWidth();
        var target = open ? ClampPanelWidth(panelColumnWidth) : 0;
        if (open) panelColumnWidth = target;
        PanelSplitter.Visibility = open && IsTouchPresent() ? Visibility.Visible : Visibility.Collapsed;
        // Auto/Star columns report a negative Width.Value, so the starting width is clamped to zero.
        var from = Math.Max(0, PanelColumn.ActualWidth > 0 ? PanelColumn.ActualWidth : PanelColumn.Width.Value);
        panelColumnTimer?.Stop();
        panelColumnTimer = null;
        if (Math.Abs(from - target) < 0.5)
        {
            PanelColumn.Width = new GridLength(target);
            if (!open) CollapseClosedPanels();
            return;
        }

        var started = DateTime.UtcNow;
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(16);
        timer.Tick += (_, _) =>
        {
            var t = Math.Clamp((DateTime.UtcNow - started).TotalMilliseconds / PanelColumnDurationMs, 0, 1);
            var eased = t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
            PanelColumn.Width = new GridLength(Math.Max(0, from + (target - from) * eased));
            if (t < 1) return;
            timer.Stop();
            if (panelColumnTimer == timer) panelColumnTimer = null;
            if (!open) CollapseClosedPanels();
        };
        panelColumnTimer = timer;
        timer.Start();
    }

    private void CollapseClosedPanels()
    {
        if (!ViewModel.ShowLyrics && LyricsPanel.Visibility == Visibility.Visible) LyricsPanel.Visibility = Visibility.Collapsed;
        if (!ViewModel.ShowQueue && QueuePanel.Visibility == Visibility.Visible) QueuePanel.Visibility = Visibility.Collapsed;
        if (!ShowSettingsPanel && activeSidebarPage == null) SidebarHost.Visibility = Visibility.Collapsed;
    }

    // The title bar hides on idle, so the docked panels only need to follow their top offset.
    private void UpdateDockedPanelChrome(bool revealed)
    {
        UpdateDockedPanelOffset(SidebarHost, SidebarTransform, ref SidebarPinnedChromeStoryboard, revealed);
    }

    private Storyboard? SidebarPinnedChromeStoryboard;

    private static void UpdateDockedPanelOffset(FrameworkElement panel, TranslateTransform transform, ref Storyboard? activeStoryboard, bool revealed)
    {
        if (panel.Visibility != Visibility.Visible) return;

        var target = PinnedLyricsMargin(revealed);
        if (panel.Margin == target) return;

        activeStoryboard?.Stop();
        var storyboard = new Storyboard();

        // The panel's top offset is animated through its transform so the row layout does not reflow each frame.
        var fromOffset = panel.Margin.Top - target.Top;
        panel.Margin = target;
        transform.Y = fromOffset;
        var offset = new DoubleAnimation
        {
            From = fromOffset, To = 0, Duration = TimeSpan.FromMilliseconds(160),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        Storyboard.SetTarget(offset, transform);
        Storyboard.SetTargetProperty(offset, "Y");
        storyboard.Children.Add(offset);

        activeStoryboard = storyboard;
        storyboard.Begin();
    }

    // The lyrics panel is provided by the lyrics extension. Without it, the panel stays empty and the button is hidden.
    private void AttachLyricsView()
    {
        var provider = LyricsExtensionHost.View;
        if (ReferenceEquals(provider, attachedLyricsProvider) && lyricsView != null) return;
        LyricsPanel.Children.Clear();
        lyricsView = null;
        attachedLyricsProvider = provider;
        if (provider == null) return;
        try
        {
            if (provider.Create(new LyricsHostAdapter(ViewModel)) is not FrameworkElement element) return;
            LyricsPanel.Children.Add(element);
            lyricsView = element as ILyricsActivation;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Lyrics view failed to create: {ex}");
        }
    }

    private static Thickness PinnedLyricsMargin(bool revealed) => new(0, revealed ? 48 : 24, 0, 0);

    public static Visibility ToVisibility(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    public void Dispose()
    {
        timer.Stop();
        hoverTimer.Stop();
        ViewModel.PropertyChanged -= OnViewModelChanged;
        StopWaveformAnimation();
        ViewModel.AdvancedConsoleRequested -= OnAdvancedConsoleRequested;
        ViewModel.PlaybackEnded -= OnPlaybackEnded;
        menus.Hide();
        AdvancedConsoleAnchor.Flyout.Hide();
        VolumeFlyout.Hide();
        menus.Dispose();
        VideoView.Dispose();
    }
}
