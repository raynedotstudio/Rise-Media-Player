using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using Windows.System;

namespace Rise.App.Player;

public sealed partial class PlayerPage : UserControl, IDisposable
{
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer timer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer hoverTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer lyricsTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer lyricsScrollIdleTimer;
    private bool lyricsUserScrolling;
    private readonly List<(LyricLine Line, Border RowHost, FrameworkElement Container, ScaleTransform Scale, List<WordVisual> Words)> lyricVisuals = new();
    private LyricLine? lastAnimatedLyric;
    private double lastMusicShiftX;
    private double lastMusicShiftY = double.NaN;

    private sealed class WordVisual
    {
        public required LyricWord Word { get; init; }
        public required TextBlock Block { get; init; }
        public required CompositeTransform Transform { get; init; }
        public bool IsLit { get; set; }
    }
    private MediaProperties? lastTrackProps;
    private bool lyricsDirty;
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
        ViewModel = viewModel;
        InitializeComponent();
        menus = new PlayerMenus(viewModel, owner);
        OptionsButton.Flyout = menus.Options;
        TracksButton.Flyout = menus.Tracks;
        ViewModel.AdvancedConsoleRequested += OnAdvancedConsoleRequested;
        ViewModel.AddCustomVisualiserRequested += async (_, _) => await ViewModel.ImportCustomVisualisersAsync(windowHandle);
        ViewModel.AddMpvPluginRequested += async (_, _) => await ViewModel.ImportMpvPluginsAsync(windowHandle);
        ViewModel.CopySnapshotRequested += async (_, _) => await CopySnapshotToClipboardAsync();
        ViewModel.SaveSnapshotRequested += async (_, _) => await SaveSnapshotAsAsync();
        ViewModel.LoadLrcRequested += async (_, _) => await PickAndLoadLrcAsync();
        ViewModel.LyricsChanged += (_, _) =>
        {
            UpdateLyricsAttribution();
            if (ViewModel.ShowLyrics) RebuildLyricsView();
            else lyricsDirty = true;
        };
        ViewModel.ActiveLyricLineChanged += (_, line) => AnimateActiveLyric(line);
        ViewModel.VisualisationChanging += (_, _) => AnimateVisualiserTransition(fadeOut: true);
        ViewModel.VisualisationChanged += (_, _) => AnimateVisualiserTransition(fadeOut: false);
        ViewModel.PlaybackEnded += OnPlaybackEnded;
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
        lyricsTimer = DispatcherQueue.CreateTimer();
        lyricsTimer.Interval = TimeSpan.FromMilliseconds(60);
        lyricsTimer.Tick += (_, _) => UpdateLyricWordHighlights();
        lyricsScrollIdleTimer = DispatcherQueue.CreateTimer();
        lyricsScrollIdleTimer.Interval = TimeSpan.FromMilliseconds(1500);
        lyricsScrollIdleTimer.IsRepeating = false;
        lyricsScrollIdleTimer.Tick += (_, _) => SetLyricsUserScrolling(false);
        LyricsScroll.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(OnLyricsWheel), true);
        LyricsScroll.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnLyricsTouch), true);
        RebuildLyricsView();
        ViewModel.PropertyChanged += OnViewModelChanged;
        WindowLayout.SizeChanged += (_, _) => { UpdateTransportLayout(); UpdateVideoBounds(); UpdatePopupSizes(); UpdateMusicNowPlayingShift(); };
        MediaSpace.SizeChanged += (_, _) => UpdateVideoBounds();
        Root.LayoutUpdated += (_, _) => UpdateVideoBounds();
        foreach (var flyout in menus.Flyouts) TrackFlyout(flyout);
        TrackFlyout(VolumeFlyout);
        TrackFlyout(OpenFilesFlyout);
        TrackFlyout(AdvancedConsoleAnchor.Flyout);
        TransportRow.SizeChanged += (_, _) => UpdateTransportLayout();
        Root.SizeChanged += (_, _) => { UpdateTransportLayout(); UpdateMusicNowPlayingShift(); };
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
                QueuePanel.Visibility = Visibility.Visible;
                QueuePanel.Margin = PinnedLyricsMargin(ControlsRevealed);
                HoverAnimation.SlideInX(QueuePanel);
            }
            else if (QueuePanel.Visibility == Visibility.Visible)
            {
                HoverAnimation.SlideOutX(QueuePanel, () =>
                {
                    if (!ViewModel.ShowQueue) QueuePanel.Visibility = Visibility.Collapsed;
                });
            }
            UpdateControls();
            UpdateMusicNowPlayingShift();
        }
        if (args.PropertyName == nameof(PlayerViewModel.ShowLyrics))
        {
            if (ViewModel.ShowLyrics && ViewModel.IsMusic)
            {
                if (lyricsDirty) RebuildLyricsView();
                lyricsTimer.Start();
                AnimateActiveLyric(ViewModel.ActiveLyricLine);
                ShowLyricsPanel();
            }
            else
            {
                lyricsTimer.Stop();
                HideLyricsPanel();
            }
            UpdateControls();
            UpdateMusicNowPlayingShift();
        }
        if (args.PropertyName is nameof(PlayerViewModel.Error) or nameof(PlayerViewModel.StatusMessage))
            UpdateNotificationBanner();
        if (args.PropertyName is nameof(PlayerViewModel.HasMedia) or nameof(PlayerViewModel.ShowProperties)
            or nameof(PlayerViewModel.ArtworkVisibility) or nameof(PlayerViewModel.Properties)
            or nameof(PlayerViewModel.UsesDarkVisualiserOverlay)
            or nameof(PlayerViewModel.VisualiserMode) or nameof(PlayerViewModel.IsVisualising)
            or nameof(PlayerViewModel.IsPlaying))
        {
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

    private PlayerLayoutMode appliedLayout = PlayerLayoutMode.Default;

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
            foreach (UIElement e in new UIElement[] { VolumeButton, LyricsButton, QueueButton, FullScreenButton, OptionsButton })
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
            foreach (UIElement e in new UIElement[] { VolumeButton, QueueButton, LyricsButton, TracksButton, VideoFitButton, FullScreenButton, OptionsButton })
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
            (LyricsButton, TransportControl.Lyrics, ViewModel.IsMusic),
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
            VisualiserAcrylicBrush.FallbackColor = Windows.UI.Color.FromArgb(0xD8, 0xF5, 0xF5, 0xF5);
            VisualiserAcrylicBrush.TintOpacity = 0.65;
            VisualiserAcrylicBrush.TintLuminosityOpacity = 0.72;
        }
        else
        {
            VisualiserAcrylicBrush.TintColor = Windows.UI.Color.FromArgb(0xFF, 0x1A, 0x1A, 0x1A);
            VisualiserAcrylicBrush.FallbackColor = Windows.UI.Color.FromArgb(0xCC, 0x1A, 0x1A, 0x1A);
            VisualiserAcrylicBrush.TintOpacity = 0.60;
            VisualiserAcrylicBrush.TintLuminosityOpacity = 0.68;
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

    private void UpdateControls()
    {
        var active = System.Diagnostics.Stopwatch.GetElapsedTime(lastInteraction) < TimeSpan.FromSeconds(3);
        var leaving = !pointerInside && leftTimestamp != 0
            && System.Diagnostics.Stopwatch.GetElapsedTime(leftTimestamp) < TimeSpan.FromSeconds(2);
        var keyboardFocus = keyboardControls && FocusManager.GetFocusedElement(WindowLayout.XamlRoot) is Control { FocusState: FocusState.Keyboard };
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
        if (FocusManager.GetFocusedElement(WindowLayout.XamlRoot) is TextBox) return;
        if (ViewModel.HasMedia)
        {
            keyboardControls = true;
            RecordInteraction();
            UpdateControls();
        }
        if (args.Key == VirtualKey.Tab && ViewModel.HasMedia && FocusManager.GetFocusedElement(WindowLayout.XamlRoot) is not Control)
        {
            PlayPauseButton.Focus(FocusState.Keyboard);
            args.Handled = true;
            return;
        }
        if (!ViewModel.HasMedia) return;
        var focused = FocusManager.GetFocusedElement(WindowLayout.XamlRoot);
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
                ? "Insert a DVD into your optical drive. Playback will start automatically once detected."
                : "Insert an Audio CD into your optical drive. Playback will start automatically once detected.",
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
            Title = dvd ? "Insert DVD" : "Insert Audio CD",
            Content = content,
            CloseButtonText = "Cancel",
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
        if (sender is Grid row) SetQueueRowHovered(row, true);
    }

    private void OnQueueRowPointerExited(object sender, PointerRoutedEventArgs args)
    {
        if (sender is Grid row) SetQueueRowHovered(row, false);
    }

    private void SetQueueRowHovered(Grid row, bool hovered)
    {
        var isCurrent = row.DataContext is QueueItem { IsCurrent: true };
        var showPlayPause = hovered && isCurrent;
        foreach (var child in row.Children)
        {
            switch (child)
            {
                case Grid iconHost when iconHost.Children.OfType<Button>().FirstOrDefault() is { } button:
                    iconHost.Children.OfType<Grid>().ToList().ForEach(g => g.Visibility = showPlayPause ? Visibility.Collapsed : Visibility.Visible);
                    button.Visibility = showPlayPause ? Visibility.Visible : Visibility.Collapsed;
                    if (button.Content is FontIcon icon) icon.Glyph = ViewModel.PlayPauseGlyph;
                    break;
                case Button remove when remove.Tag is QueueItem:
                    remove.Opacity = hovered ? 1 : 0;
                    break;
            }
        }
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

    private void OnVolumeRequested(object? sender, EventArgs args)
    {
        menus.Hide();
        VolumeFlyout.ShowAt(OptionsButton);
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
            ViewModel.StatusMessage = $"Volume: {ViewModel.Volume}%";
        }
        else if (activeGesture == GestureMode.HorizontalSeek)
        {
            double targetMs = Math.Clamp(gestureStartPosition + dx * 200.0, 0, ViewModel.Duration);
            ViewModel.Seek(targetMs);
            ViewModel.StatusMessage = $"Seek: {TimeSpan.FromMilliseconds(targetMs):m\\:ss}";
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

    private void OnDismissNotificationClick(object sender, RoutedEventArgs args)
    {
        ViewModel.Error = "";
        ViewModel.StatusMessage = "";
    }

    private void UpdateNotificationBanner()
    {
        var hasError = !string.IsNullOrWhiteSpace(ViewModel.Error);
        var hasStatus = !string.IsNullOrWhiteSpace(ViewModel.StatusMessage);
        if (!hasError && !hasStatus)
        {
            if (NotificationBanner.Visibility != Visibility.Visible) return;
            var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
            var duration = new Duration(TimeSpan.FromMilliseconds(180));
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

        NotificationTitle.Text = hasError ? "Something went wrong" : "Notice";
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
            var duration = new Duration(TimeSpan.FromMilliseconds(220));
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
            ViewModel.StatusMessage = "Snapshot copied to clipboard.";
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
                ViewModel.StatusMessage = $"Snapshot saved to {file.Path}";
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
            ViewModel.SetLyrics(LrcParser.Parse(content));
        }
        catch (Exception ex) { ViewModel.Error = ex.Message; }
    }

    private Storyboard? LyricsPinnedChromeStoryboard;
    private Storyboard? QueuePinnedChromeStoryboard;

    private void OnLyricsButtonClick(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.IsMusic) return;
        ViewModel.ToggleLyricsCommand.Execute(null);
    }

    private void ShowLyricsPanel()
    {
        LyricsPanel.Visibility = Visibility.Visible;
        LyricsPanel.Margin = PinnedLyricsMargin(ControlsRevealed);
        HoverAnimation.SlideInX(LyricsPanel);
        UpdateMusicNowPlayingShift();
    }

    // The title bar hides on idle, so the docked panels only need to follow their top offset.
    private void UpdateDockedPanelChrome(bool revealed)
    {
        UpdateDockedPanelOffset(LyricsPanel, LyricsPanelTransform, ref LyricsPinnedChromeStoryboard, revealed);
        UpdateDockedPanelOffset(QueuePanel, QueuePanelTransform, ref QueuePinnedChromeStoryboard, revealed);
    }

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
            From = fromOffset, To = 0, Duration = TimeSpan.FromMilliseconds(260),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        Storyboard.SetTarget(offset, transform);
        Storyboard.SetTargetProperty(offset, "Y");
        storyboard.Children.Add(offset);

        activeStoryboard = storyboard;
        storyboard.Begin();
    }

    private static Thickness PinnedLyricsMargin(bool revealed) => new(0, revealed ? 48 : 0, 0, 0);

    private void HideLyricsPanel()
    {
        HoverAnimation.SlideOutX(LyricsPanel, () => LyricsPanel.Visibility = Visibility.Collapsed);
        UpdateMusicNowPlayingShift();
    }

    // Unison requires the credit to link to the song page and the submitter's curator page.
    private void UpdateLyricsAttribution()
    {
        var source = ViewModel.LyricsSource;
        LyricsAttribution.Visibility = string.IsNullOrEmpty(source) ? Visibility.Collapsed : Visibility.Visible;
        LyricsAttribution.Inlines.Clear();
        if (string.IsNullOrEmpty(source)) return;

        if (ViewModel.LyricsVideoId.Length > 0 && source == "Lyrics from Unison")
        {
            LyricsAttribution.Inlines.Add(new Run { Text = "Lyrics from " });
            LyricsAttribution.Inlines.Add(CreateLink("Unison", $"https://unison.betterlyrics.org/song/{ViewModel.LyricsVideoId}"));
            if (ViewModel.LyricsSubmitter.Length > 0)
            {
                LyricsAttribution.Inlines.Add(new Run { Text = " \u00B7 submitted by " });
                var curator = ViewModel.LyricsSubmitterKeyId.Length > 0
                    ? $"https://unison.betterlyrics.org/curator/{ViewModel.LyricsSubmitterKeyId}"
                    : $"https://unison.betterlyrics.org/song/{ViewModel.LyricsVideoId}";
                LyricsAttribution.Inlines.Add(CreateLink(ViewModel.LyricsSubmitter, curator));
            }
            return;
        }

        LyricsAttribution.Inlines.Add(new Run { Text = source });
    }

    private static Hyperlink CreateLink(string text, string url)
    {
        var link = new Hyperlink { NavigateUri = new Uri(url) };
        link.Inlines.Add(new Run { Text = text });
        return link;
    }

    private void RebuildLyricsView()
    {
        lyricsDirty = false;
        LyricsStack.Children.Clear();
        lyricVisuals.Clear();
        lastAnimatedLyric = null;

        foreach (var line in ViewModel.DisplayLyricsLines)
        {
            var scale = new ScaleTransform { ScaleX = 0.86, ScaleY = 0.86 };
            var isCredits = !line.HasTimestamp;
            FrameworkElement container;
            var wordVisuals = new List<WordVisual>();

            if (line.HasWordTiming)
            {
                var wrap = new WordWrapPanel
                {
                    RenderTransformOrigin = new Windows.Foundation.Point(0, 0.5),
                    RenderTransform = scale
                };
                foreach (var word in line.Words)
                {
                    var hasTrailingSpace = word.Text.Length > 0 && char.IsWhiteSpace(word.Text[^1]);
                    var display = word.Text.TrimEnd();
                    if (display.Length == 0) continue;
                    var transform = new CompositeTransform { ScaleX = 0.95, ScaleY = 0.95, TranslateY = 0 };
                    var tb = new TextBlock
                    {
                        Text = display,
                        FontSize = 24,
                        FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                        Opacity = 0.38,
                        Margin = hasTrailingSpace ? new Thickness(0, 0, 7, 0) : new Thickness(0),
                        RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.7),
                        RenderTransform = transform
                    };
                    wrap.Children.Add(tb);
                    wordVisuals.Add(new WordVisual { Word = word, Block = tb, Transform = transform });
                }
                container = wrap;
            }
            else
            {
                container = new TextBlock
                {
                    Text = line.Text,
                    FontSize = isCredits ? 16 : 24,
                    FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                    TextWrapping = TextWrapping.Wrap,
                    Opacity = isCredits ? 0.7 : 1,
                    RenderTransformOrigin = new Windows.Foundation.Point(0, 0.5),
                    RenderTransform = scale
                };
            }

            var hoverBg = Application.Current.Resources["SubtleFillColorSecondaryBrush"] as Brush;
            var pressedBg = Application.Current.Resources["SubtleFillColorTertiaryBrush"] as Brush;
            var normalBg = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            var rowHost = new Border
            {
                Padding = new Thickness(10, 3, 10, 3),
                Margin = new Thickness(0),
                CornerRadius = new CornerRadius(4),
                Background = normalBg,
                Child = container
            };
            rowHost.PointerEntered += (_, _) => rowHost.Background = hoverBg;
            rowHost.PointerExited += (_, _) => rowHost.Background = normalBg;
            rowHost.PointerPressed += (_, _) => rowHost.Background = pressedBg;
            rowHost.PointerReleased += (_, _) => rowHost.Background = hoverBg;
            if (line.HasTimestamp)
                rowHost.Tapped += (_, _) => ViewModel.Seek(line.TimeMs);

            LyricsStack.Children.Add(rowHost);
            lyricVisuals.Add((line, rowHost, container, scale, wordVisuals));
        }

        AnimateActiveLyric(ViewModel.ActiveLyricLine);
    }

    // Only real user input marks scrolling; programmatic ChangeView calls for the active line must not.
    // Scrolling by the user shows every line at full opacity; the distance-based fade returns once input settles.
    private void OnLyricsWheel(object sender, PointerRoutedEventArgs e) => MarkLyricsUserScrolling();

    private void OnLyricsTouch(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Mouse) MarkLyricsUserScrolling();
    }

    private void MarkLyricsUserScrolling()
    {
        SetLyricsUserScrolling(true);
        lyricsScrollIdleTimer.Stop();
        lyricsScrollIdleTimer.Start();
    }

    private void SetLyricsUserScrolling(bool scrolling)
    {
        if (lyricsUserScrolling == scrolling) return;
        lyricsUserScrolling = scrolling;
        lastAnimatedLyric = null;
        AnimateActiveLyric(ViewModel.ActiveLyricLine);
    }

    private void AnimateActiveLyric(LyricLine? active)
    {
        if (ReferenceEquals(lastAnimatedLyric, active) && active != null) return;
        lastAnimatedLyric = active;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(280));
        var storyboard = new Storyboard();

        var activeIndex = -1;
        for (var i = 0; i < lyricVisuals.Count; i++)
            if (ReferenceEquals(lyricVisuals[i].Line, active)) { activeIndex = i; break; }

        Border? activeHost = null;
        for (var index = 0; index < lyricVisuals.Count; index++)
        {
            var (line, rowHost, container, scale, words) = lyricVisuals[index];
            var isCurrent = index == activeIndex;
            if (isCurrent) activeHost = rowHost;

            rowHost.Margin = isCurrent ? new Thickness(0, 8, 0, 8) : new Thickness(0);

            // Opacity falls off geometrically with distance from the active line, in both directions, with a floor.
            var distance = activeIndex < 0 ? 0 : Math.Abs(index - activeIndex);
            var targetOpacity = isCurrent ? 1.0
                : Math.Max(0.05, 0.8 - 0.12 * (distance - 1));
            if (lyricsUserScrolling) targetOpacity = 1.0;
            var targetScale = isCurrent ? 1.0 : 0.86;
            var textBrush = (Brush)Application.Current.Resources[isCurrent ? "AccentTextFillColorPrimaryBrush" : "TextFillColorPrimaryBrush"];
            if (container is TextBlock single) single.Foreground = textBrush;
            foreach (var w in words) w.Block.Foreground = textBrush;

            var opAnim = new DoubleAnimation { To = targetOpacity, Duration = duration, EasingFunction = ease };
            Storyboard.SetTarget(opAnim, container);
            Storyboard.SetTargetProperty(opAnim, "Opacity");
            storyboard.Children.Add(opAnim);

            var sxAnim = new DoubleAnimation { To = targetScale, Duration = duration, EasingFunction = ease };
            Storyboard.SetTarget(sxAnim, scale);
            Storyboard.SetTargetProperty(sxAnim, "ScaleX");
            storyboard.Children.Add(sxAnim);

            var syAnim = new DoubleAnimation { To = targetScale, Duration = duration, EasingFunction = ease };
            Storyboard.SetTarget(syAnim, scale);
            Storyboard.SetTargetProperty(syAnim, "ScaleY");
            storyboard.Children.Add(syAnim);

            if (!isCurrent && words.Count > 0)
            {
                foreach (var w in words)
                {
                    if (!w.IsLit) continue;
                    w.IsLit = false;
                    AnimateWord(w, lit: false);
                }
            }
        }

        storyboard.Begin();

        if (activeHost != null && LyricsPanel.Visibility == Visibility.Visible && !lyricsUserScrolling)
        {
            try
            {
                var pt = activeHost.TransformToVisual(LyricsStack).TransformPoint(new Windows.Foundation.Point(0, 0));
                var topOffset = Math.Max(0, pt.Y - 4);
                LyricsScroll.ChangeView(null, topOffset, null, disableAnimation: false);
            }
            catch { }
        }
    }

    private void UpdateLyricWordHighlights()
    {
        if (!ViewModel.ShowLyrics || !ViewModel.HasMedia) return;
        ViewModel.SyncLyrics();
        var active = ViewModel.ActiveLyricLine;
        if (active == null || !active.HasWordTiming) return;

        var pos = ViewModel.CurrentPositionMs;
        foreach (var (line, _, _, _, words) in lyricVisuals)
        {
            if (!ReferenceEquals(line, active)) continue;
            foreach (var w in words)
            {
                var shouldLight = w.Word.TimeMs <= pos + 80;
                if (shouldLight == w.IsLit) continue;
                w.IsLit = shouldLight;
                AnimateWord(w, shouldLight);
            }
            break;
        }
    }

    private static void AnimateWord(WordVisual w, bool lit)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(160));
        var sb = new Storyboard();

        var op = new DoubleAnimation { To = lit ? 1.0 : 0.35, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(op, w.Block);
        Storyboard.SetTargetProperty(op, "Opacity");
        sb.Children.Add(op);

        var sx = new DoubleAnimation { To = lit ? 1.05 : 0.94, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(sx, w.Transform);
        Storyboard.SetTargetProperty(sx, "ScaleX");
        sb.Children.Add(sx);

        var sy = new DoubleAnimation { To = lit ? 1.05 : 0.94, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(sy, w.Transform);
        Storyboard.SetTargetProperty(sy, "ScaleY");
        sb.Children.Add(sy);

        var ty = new DoubleAnimation { To = lit ? -2.5 : 0.0, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(ty, w.Transform);
        Storyboard.SetTargetProperty(ty, "TranslateY");
        sb.Children.Add(ty);

        sb.Begin();
    }

    private sealed class WordWrapPanel : Panel
    {
        protected override Windows.Foundation.Size MeasureOverride(Windows.Foundation.Size availableSize)
        {
            double x = 0, y = 0, rowHeight = 0, maxWidth = 0;
            var limit = double.IsInfinity(availableSize.Width) ? double.MaxValue : availableSize.Width;
            foreach (var child in Children)
            {
                child.Measure(new Windows.Foundation.Size(limit, availableSize.Height));
                var sz = child.DesiredSize;
                if (x > 0 && x + sz.Width + margin > limit)
                {
                    maxWidth = Math.Max(maxWidth, x);
                    x = 0;
                    y += rowHeight + 4;
                    rowHeight = 0;
                }
                x += sz.Width;
                rowHeight = Math.Max(rowHeight, sz.Height);
            }
            maxWidth = Math.Max(maxWidth, x);
            return new Windows.Foundation.Size(maxWidth, y + rowHeight);
        }

        private const double margin = 0;

        protected override Windows.Foundation.Size ArrangeOverride(Windows.Foundation.Size finalSize)
        {
            double x = 0, y = 0, rowHeight = 0;
            foreach (var child in Children)
            {
                var sz = child.DesiredSize;
                if (x > 0 && x + sz.Width > finalSize.Width)
                {
                    x = 0;
                    y += rowHeight + 4;
                    rowHeight = 0;
                }
                child.Arrange(new Windows.Foundation.Rect(x, y, sz.Width, sz.Height));
                x += sz.Width;
                rowHeight = Math.Max(rowHeight, sz.Height);
            }
            return finalSize;
        }
    }

    public void Dispose()
    {
        timer.Stop();
        hoverTimer.Stop();
        lyricsTimer.Stop();
        ViewModel.PropertyChanged -= OnViewModelChanged;
        ViewModel.AdvancedConsoleRequested -= OnAdvancedConsoleRequested;
        ViewModel.PlaybackEnded -= OnPlaybackEnded;
        menus.Hide();
        AdvancedConsoleAnchor.Flyout.Hide();
        VolumeFlyout.Hide();
        menus.Dispose();
        VideoView.Dispose();
    }
}
