using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Rise.App.Player.Extensions;
using Rise.App.Player.Services;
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
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer overlayHideTimer;
    private readonly SidebarColumnController sidebarColumn;
    private readonly QueueListAnimator queueAnimator;
    private double lastMusicShiftX;
    private double lastMusicShiftY = double.NaN;
    private MediaProperties? lastTrackProps;
    private readonly IntPtr windowHandle;
    private readonly PlayerMenus menus;
    private long lastInteraction = System.Diagnostics.Stopwatch.GetTimestamp();
    private long leftTimestamp;
    private bool seeking;
    private bool keyboardControls;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer volumeHoldTimer = null!;
    private bool volumeHoldTriggered;
    private bool transportHoldTriggered;
    private bool touchControls;
    private bool pointerInside;
    private int openFlyouts;
    private bool controlsHiding;
    private Point lastPointer;
    private double lastCompactTargetY = double.NaN;

    public PlayerViewModel ViewModel { get; }
    internal bool ControlsRevealed { get; private set; } = true;
    internal event EventHandler? ControlsRevealedChanged;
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
        InitializeTransportLayout();
        ViewModel.TransportLayoutChanged += (_, _) => { ArrangeTransportItems(); UpdateTransportLayout(); };
        ViewModel.SubscribeExtensionViews();
        ViewModel.ExtensionsReloaded += ViewModel.SubscribeExtensionViews;
        ViewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(PlayerViewModel.SidebarElement)) OnSidebarElementChanged(ViewModel.SidebarElement);
        };
        sidebarColumn = new SidebarColumnController(
            PanelColumn, SidebarHost, SidebarTransform, PanelSplitter, WindowLayout, Root,
            DispatcherQueue.CreateTimer());
        sidebarColumn.Finished += CollapseClosedPanels;
        queueAnimator = new QueueListAnimator(QueueList, DispatcherQueue, () => ViewModel.PlayPauseGlyph);
        menus = new PlayerMenus(viewModel, owner, ToggleVideoPanel, ToggleSettingsPanelFromMenu, ShowBarFlyoutFromMenu);
        OptionsButton.Flyout = menus.Options;
        TracksButton.Flyout = menus.Subtitles;
        SpeedButton.Flyout = menus.Speed;
        LyricsButton.ContextFlyout = LyricsFontMenu.Create();
        ViewModel.AdvancedConsoleRequested += OnAdvancedConsoleRequested;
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
        SeekSlider.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnSeekPressed), true);
        SeekSlider.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnSeekReleased), true);
        SeekSlider.PointerCaptureLost += (_, _) => { seeking = false; HideSeekToolTip(); };
        timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(500);
        timer.Tick += (_, _) => { if (!seeking) ViewModel.Refresh(); };
        hoverTimer = DispatcherQueue.CreateTimer();
        hoverTimer.Interval = TimeSpan.FromMilliseconds(100);
        hoverTimer.Tick += (_, _) => UpdateHover();
        overlayHideTimer = DispatcherQueue.CreateTimer();
        overlayHideTimer.Interval = TimeSpan.FromMilliseconds(600);
        overlayHideTimer.IsRepeating = false;
        overlayHideTimer.Tick += (_, _) => HideTransportOverlays();
        ViewModel.PropertyChanged += OnViewModelChanged;
        ApplySubtitleOverlayStyle(ViewModel.CurrentSubtitleStyle);
        ViewModel.QueueChanged += (_, _) => RefreshQueueList();
        ViewModel.ControlsVisibilityChanged += (_, _) => UpdateControls();
        ViewModel.QueueShuffleChanging += (_, _) => AnimateQueueShuffle();
        RefreshQueueList();
        WindowLayout.SizeChanged += (_, _) => { UpdateTransportLayout(); UpdateVideoBounds(); UpdatePopupSizes(); UpdateMusicNowPlayingShift(); };
        MediaSpace.SizeChanged += (_, _) => { UpdateVideoBounds(); UpdateControls(); };
        Root.LayoutUpdated += (_, _) => UpdateVideoBounds();
        VideoView.AddHandler(UIElement.RightTappedEvent, new RightTappedEventHandler(OnVideoRightTapped), true);
        VideoView.AddHandler(UIElement.TappedEvent, new TappedEventHandler(OnVideoTapped), true);
        VideoView.AddHandler(UIElement.DoubleTappedEvent, new DoubleTappedEventHandler(OnVideoDoubleTapped), true);
        VideoArea.PointerPressed += OnSphericalPointerPressed;
        VideoArea.PointerMoved += OnSphericalPointerMoved;
        VideoArea.PointerReleased += OnSphericalPointerReleased;
        VideoArea.PointerCaptureLost += OnSphericalPointerReleased;
        VideoArea.PointerWheelChanged += OnSphericalPointerWheel;
        foreach (var flyout in menus.Flyouts) TrackFlyout(flyout);
        TrackFlyout(VolumeFlyout);
        InitializeVolumeMuteGesture();
        InitializeTransportHoldGesture(PreviousButton, ViewModel.PreviousCommand, ViewModel.SeekHoldBackCommand, -1);
        InitializeTransportHoldGesture(NextButton, ViewModel.NextCommand, ViewModel.SeekHoldForwardCommand, 1);
        TrackFlyout(OpenFilesFlyout);
        TrackFlyout(AdvancedConsoleAnchor.Flyout);
        TransportRow.SizeChanged += (_, _) => UpdateTransportLayout();
        Root.SizeChanged += (_, _) => { UpdateTransportLayout(); UpdateMusicNowPlayingShift(); };
        // The toolkit splitter has no drag-complete event, so save when the pointer is released over it.
        PanelSplitter.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => sidebarColumn.RememberWidth()), handledEventsToo: true);
        PanelSplitter.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => sidebarColumn.RememberWidth()), handledEventsToo: true);
        UpdateTransportLayout();
        UpdateControls();
    }

    public void AttachRenderer(MpvPlaybackService playback) => VideoView.Attach(playback);

    private void TrackFlyout(Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase flyout)
    {
        flyout.Opened += (_, _) => { openFlyouts++; RecordInteraction(); UpdateControls(); };
        flyout.Closed += (_, _) => { openFlyouts = Math.Max(0, openFlyouts - 1); RecordInteraction(); UpdateHover(); };
    }

    // The overlay replaces mpv's subtitle drawing, so every style option is applied here.
    internal void ApplySubtitleOverlayStyle(PlayerSettings.SubtitleStyle style)
    {
        SubtitleStyling.ApplyText(SubtitleOverlayText, SubtitleShadowText, SubtitleShadowOffset, style);
        SubtitleStyling.ApplyDropShadow(SubtitleOverlayText, style);
        SecondarySubtitleOverlayText.FontSize = SubtitleOverlayText.FontSize;
        SecondarySubtitleOverlayText.FontFamily = SubtitleOverlayText.FontFamily;
        SecondarySubtitleOverlayText.Foreground = SubtitleOverlayText.Foreground;
        SubtitleOverlay.Padding = new Thickness(style.Padding);
        SubtitleOverlay.CornerRadius = new CornerRadius(style.CornerRadius);
        SubtitleOverlay.Margin = new Thickness(24, 0, 24, style.BottomMargin);
        SubtitleOverlay.Background = SubtitleStyling.BoxBackground(style);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(PlayerViewModel.VideoAspect)) UpdateControls();
        if (args.PropertyName == nameof(PlayerViewModel.CurrentSubtitleStyle)) ApplySubtitleOverlayStyle(ViewModel.CurrentSubtitleStyle);
        if (args.PropertyName == nameof(PlayerViewModel.IsFullScreen))
        {
            RecordInteraction();
            UpdateControls();
        }
        if (args.PropertyName == nameof(PlayerViewModel.HasMedia))
        {
            if (ViewModel.HasMedia) { timer.Start(); hoverTimer.Start(); RecordInteraction(); } else { timer.Stop(); hoverTimer.Stop(); }
            if (!ViewModel.HasMedia) { menus.Hide(); _ = ViewModel.RefreshDiscAvailabilityAsync(); }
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
            var lyricsOpen = ViewModel.ShowLyrics && ViewModel.IsMusic;
            if (lyricsOpen) ShowSidebarPage(LyricsPanel);
            else HideSidebarPage(LyricsPanel);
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
            or nameof(PlayerViewModel.CanFullScreen))
        {
            UpdateTransportLayout();
        }
    }

    private readonly Dictionary<TransportControl, UIElement> transportElements = new();
    private readonly Dictionary<TransportSection, StackPanel> transportSections = new();

    private void InitializeTransportLayout()
    {
        transportElements[TransportControl.Play] = PlayPauseButton;
        transportElements[TransportControl.SkipBack] = SkipBackButton;
        transportElements[TransportControl.Previous] = PreviousButton;
        transportElements[TransportControl.Next] = NextButton;
        transportElements[TransportControl.SkipForward] = SkipForwardButton;
        transportElements[TransportControl.Chapters] = ChaptersButton;
        transportElements[TransportControl.Time] = TimeInformation;
        transportElements[TransportControl.Volume] = VolumeButton;
        transportElements[TransportControl.Tracks] = TracksButton;
        transportElements[TransportControl.Lyrics] = LyricsButton;
        transportElements[TransportControl.Queue] = QueueButton;
        transportElements[TransportControl.Fit] = VideoFitButton;
        transportElements[TransportControl.FullScreen] = FullScreenButton;
        transportElements[TransportControl.Settings] = SettingsPanelButton;
        transportElements[TransportControl.Speed] = SpeedButton;
        transportElements[TransportControl.Share] = ShareButton;
        transportElements[TransportControl.Cast] = CastButton;
        transportElements[TransportControl.Open] = OpenButton;
        transportElements[TransportControl.OpenFileLocation] = OpenFileLocationButton;
        transportElements[TransportControl.Shuffle] = ShuffleButton;
        transportElements[TransportControl.Repeat] = RepeatButton;

        transportSections[TransportSection.Left] = LeftTransportSection;
        transportSections[TransportSection.Center] = CenterTransportSection;
        transportSections[TransportSection.Right] = RightTransportSection;
        ArrangeTransportItems();
    }

    private void ArrangeTransportItems()
    {
        // Release shuffle and repeat from the queue header first so they can be re-parented into a bar section.
        QueueHeaderControls.Children.Clear();
        foreach (var panel in transportSections.Values) panel.Children.Clear();
        foreach (var (section, panel) in transportSections)
            foreach (var control in ViewModel.TransportLayout.Items(section))
                if (control is not (TransportControl.Shuffle or TransportControl.Repeat) || !ViewModel.ShuffleRepeatInQueue)
                    panel.Children.Add(transportElements[control]);
        RightTransportSection.Children.Add(OptionsButton);
        ArrangeQueueHeaderControls();
    }

    private bool InQueueHeader(TransportControl control) =>
        ViewModel.ShuffleRepeatInQueue && control is (TransportControl.Shuffle or TransportControl.Repeat);

    // Shuffle and repeat sit in the queue header while the setting is on. Otherwise they are bar controls, placed by the layout.
    private void ArrangeQueueHeaderControls()
    {
        QueueHeaderControls.Children.Clear();
        if (!ViewModel.ShuffleRepeatInQueue) return;
        QueueHeaderControls.Children.Add(ShuffleButton);
        QueueHeaderControls.Children.Add(RepeatButton);
    }

    private readonly Dictionary<TransportControl, double> transportWidths = new();

    private static double OuterWidth(UIElement element) =>
        element.DesiredSize.Width + (element is FrameworkElement framework ? framework.Margin.Left + framework.Margin.Right : 0);

    private void UpdateTransportLayout()
    {
        var isVideo = ViewModel.Properties?.IsVideo == true;
        // The row's real width, and each visible control's real size, so the fit is decided on what is actually drawn.
        var available = TransportRow.ActualWidth;
        if (available <= 0) return;
        foreach (var (control, element) in transportElements)
            if (element.Visibility == Visibility.Visible) transportWidths[control] = OuterWidth(element);
        var controls = PlayerTransportLayout.Calculate(available, transportWidths, OuterWidth(OptionsButton), isVideo,
            ViewModel.TransportLayout, ViewModel.TimeOnSeekBar, ViewModel.ShuffleRepeatInQueue);
        QueueTabs.Visibility = isVideo ? Visibility.Collapsed : Visibility.Visible;
        if (isVideo && queueAlbumTabSelected)
        {
            QueueTabs.SelectedIndex = 0;
        }
        // In the queue header, shuffle and repeat are not bar controls, so the bar's fit does not decide their visibility.
        foreach (var (element, control, isAvailable) in new (UIElement, TransportControl, bool)[]
        {
            (SkipBackButton, TransportControl.SkipBack, ViewModel.CanSeek),
            (PreviousButton, TransportControl.Previous, true),
            (NextButton, TransportControl.Next, true),
            (SkipForwardButton, TransportControl.SkipForward, ViewModel.CanSeek),
            (ChaptersButton, TransportControl.Chapters, ViewModel.HasChapters),
            (TimeInformation, TransportControl.Time, true),
            (VolumeButton, TransportControl.Volume, ViewModel.CanSetVolume),
            (RepeatButton, TransportControl.Repeat, true),
            (QueueButton, TransportControl.Queue, ViewModel.HasMultipleFiles),
            (ShuffleButton, TransportControl.Shuffle, true),
            (LyricsButton, TransportControl.Lyrics, !isVideo && ViewModel.CanShowSidebar),
            (TracksButton, TransportControl.Tracks, isVideo && ViewModel.CanShowTracks),
            (VideoFitButton, TransportControl.Fit, ViewModel.CanSetVideoFit && !ViewModel.VideoFitsArea(MediaSpace.ActualWidth, MediaSpace.ActualHeight)),
            (FullScreenButton, TransportControl.FullScreen, ViewModel.CanFullScreen),
            (SettingsPanelButton, TransportControl.Settings, true),
            (SpeedButton, TransportControl.Speed, ViewModel.CanUseAdvanced),
            (ShareButton, TransportControl.Share, ViewModel.CanOpenFileLocation),
            (CastButton, TransportControl.Cast, ViewModel.HasMedia),
            (OpenButton, TransportControl.Open, true),
            (OpenFileLocationButton, TransportControl.OpenFileLocation, ViewModel.CanOpenFileLocation)
        })
            element.Visibility = ((InQueueHeader(control) || (controls & control) != 0) && isAvailable).ToVisibility();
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

        // Only force a theme where the panel sits on a fixed dark surface; otherwise follow the app theme.
        var darkCards = ViewModel.Properties?.IsVideo == true || (ViewModel.IsVisualising && !transparentVis);
        var cardTheme = darkCards ? ElementTheme.Dark : ElementTheme.Default;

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

    // Moves bottom-anchored video overlays up by the controls' height while the controls are shown, so they stay above them.
    private void LiftAboveControls(FrameworkElement element, bool controlsShown)
    {
        var gap = 12;
        var controlsHeight = ControlsSurface.ActualHeight > 0 ? ControlsSurface.ActualHeight : 116;
        var target = controlsShown ? -(controlsHeight + gap) : 0;
        if (element.RenderTransform is not TranslateTransform transform)
        {
            transform = new TranslateTransform();
            element.RenderTransform = transform;
        }
        if (Math.Abs(transform.Y - target) < 0.5) return;
        HoverAnimation.AnimateY(element, target);
    }

    private void UpdateControls()
    {
        var dismissSeconds = PlayerSettingsStore.Instance.LoadControlsDismissSeconds();
        var active = dismissSeconds == 0 || System.Diagnostics.Stopwatch.GetElapsedTime(lastInteraction) < TimeSpan.FromSeconds(dismissSeconds);
        var leaving = !pointerInside && leftTimestamp != 0
            && System.Diagnostics.Stopwatch.GetElapsedTime(leftTimestamp) < TimeSpan.FromSeconds(2);
        var keyboardFocus = keyboardControls && FocusedElement() is Control { FocusState: FocusState.Keyboard };
        var showWhenPaused = PlayerSettingsStore.Instance.LoadControlsShowWhenPaused();
        var reveal = !ViewModel.HasMedia || (showWhenPaused && !ViewModel.IsPlaying) || (active && pointerInside) || leaving
            || (active && (keyboardControls || touchControls))
            || keyboardFocus || openFlyouts > 0 || seeking || ViewModel.ShowProperties || ViewModel.IsBusy || ViewModel.Error.Length > 0;
        var visible = ViewModel.HasMedia && reveal;
        LiftAboveControls(SubtitleOverlay, visible);
        LiftAboveControls(SkipIntroButton, visible);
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
        else
        {
            CompactTrackCard.Visibility = Visibility.Collapsed;
            lastCompactTargetY = double.NaN;
        }
        if (ViewModel.ArtworkVisibility == Visibility.Visible)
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
        if (HandleCtrlShortcut(args)) return;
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
                TogglePlayPauseWithOverlay();
                args.Handled = true;
                break;
            case VirtualKey.K:
                ViewModel.TogglePauseCommand.Execute(null);
                args.Handled = true;
                break;
            case VirtualKey.Left when focused is not Slider:
                ViewModel.SeekByArrow(forward: false);
                if (ViewModel.Properties?.IsVideo == true) ShowTransportOverlay(SeekBackOverlay);
                args.Handled = true;
                break;
            case VirtualKey.Right when focused is not Slider:
                ViewModel.SeekByArrow(forward: true);
                if (ViewModel.Properties?.IsVideo == true) ShowTransportOverlay(SeekForwardOverlay);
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

    private void InitializeVolumeMuteGesture()
    {
        volumeHoldTimer = DispatcherQueue.CreateTimer();
        volumeHoldTimer.Interval = TimeSpan.FromMilliseconds(450);
        volumeHoldTimer.Tick += (_, _) =>
        {
            volumeHoldTimer.Stop();
            volumeHoldTriggered = true;
            ViewModel.ToggleMuteCommand.Execute(null);
            VolumeFlyout.Hide();
        };
        VolumeButton.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnVolumeButtonPointerPressed), true);
        VolumeButton.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => volumeHoldTimer.Stop()), true);
        VolumeButton.PointerExited += (_, _) => volumeHoldTimer.Stop();
        VolumeButton.PointerCanceled += (_, _) => volumeHoldTimer.Stop();
        VolumeFlyout.Opening += (_, _) =>
        {
            if (!volumeHoldTriggered) return;
            volumeHoldTriggered = false;
            VolumeFlyout.Hide();
        };
    }

    private void OnVolumeButtonPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.GetCurrentPoint(VolumeButton).Properties.IsMiddleButtonPressed)
        {
            volumeHoldTriggered = true;
            ViewModel.ToggleMuteCommand.Execute(null);
            e.Handled = true;
            return;
        }
        volumeHoldTriggered = false;
        volumeHoldTimer.Start();
    }

    private void InitializeTransportHoldGesture(Button button, System.Windows.Input.ICommand skipCommand, System.Windows.Input.ICommand seekCommand, int direction)
    {
        var holdTimer = DispatcherQueue.CreateTimer();
        holdTimer.Interval = TimeSpan.FromMilliseconds(450);
        var repeatTimer = DispatcherQueue.CreateTimer();
        repeatTimer.Interval = TimeSpan.FromMilliseconds(600);
        holdTimer.Tick += (_, _) =>
        {
            holdTimer.Stop();
            transportHoldTriggered = true;
            seekCommand.Execute(null);
            repeatTimer.Start();
        };
        repeatTimer.Tick += (_, _) => seekCommand.Execute(null);
        void StopTimers() { holdTimer.Stop(); repeatTimer.Stop(); }
        button.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (e.GetCurrentPoint(button).Properties.IsMiddleButtonPressed)
            {
                transportHoldTriggered = true;
                ViewModel.SeekToChapter(direction);
                e.Handled = true;
                return;
            }
            transportHoldTriggered = false;
            holdTimer.Start();
        }), true);
        button.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => StopTimers()), true);
        button.PointerExited += (_, _) => StopTimers();
        button.PointerCanceled += (_, _) => StopTimers();
        button.Click += (_, _) =>
        {
            if (transportHoldTriggered) { transportHoldTriggered = false; return; }
            skipCommand.Execute(null);
        };
    }

    private bool HandleCtrlShortcut(KeyRoutedEventArgs args)
    {
        var ctrl = IsKeyDown(VirtualKey.Control);
        var shift = IsKeyDown(VirtualKey.Shift);
        if (ctrl && !shift && args.Key == VirtualKey.K && ViewModel.HasMedia)
        {
            CastFlyoutHelper.ShowCastFlyout(OptionsButton, ViewModel);
            args.Handled = true;
            return true;
        }
        if (ExtensionMenuRegistry.FindShortcut(args.Key, ctrl, shift) is { } shortcut)
        {
            _ = shortcut.Host.Request(shortcut.Item.Command);
            args.Handled = true;
            return true;
        }
        if (!ViewModel.TryHandleShortcut(args.Key, ctrl, shift)) return false;
        args.Handled = true;
        return true;
    }

    private static bool IsKeyDown(VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void OnOpenFilesFlyoutOpening(object? sender, object args) => _ = ViewModel.RefreshDiscAvailabilityAsync();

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
            Background = (Brush)Application.Current.Resources["AcrylicBackgroundFillColorDefaultBrush"],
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
        queueAlbumTabSelected = QueueTabs.SelectedIndex == 1 && QueueTabs.Visibility == Visibility.Visible;
        RefreshQueueList();
    }

    private void RefreshQueueList()
    {
        if (QueueList == null || QueueEmptyText == null) return;
        QueueList.ItemsSource = queueAlbumTabSelected ? ViewModel.QueueAlbumItems : ViewModel.QueueItems;
        QueueEmptyText.Visibility = (queueAlbumTabSelected && ViewModel.QueueAlbumItems.Count == 0).ToVisibility();
        queueAnimator?.OnRefreshed();
    }

    private void AnimateQueueShuffle()
    {
        if (QueuePanel.Visibility != Visibility.Visible || QueueList == null)
        {
            queueAnimator?.CancelShuffle();
            return;
        }
        queueAnimator?.Shuffle(RefreshQueueList);
    }

    private void OnRemoveQueueItemClick(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { Tag: QueueItem item }) ViewModel.RemoveQueueItemCommand.Execute(item);
    }

    private void OnQueuePlayPauseClick(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { Tag: QueueItem { IsCurrent: false } item })
        {
            ViewModel.PlayQueueItemCommand.Execute(item);
            return;
        }
        if (ViewModel.TogglePauseCommand.CanExecute(null)) ViewModel.TogglePauseCommand.Execute(null);
    }

    private void OnMoveQueueItemUpClick(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { Tag: QueueItem item }) ViewModel.MoveQueueItemUpCommand.Execute(item);
    }

    private void OnMoveQueueItemDownClick(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { Tag: QueueItem item }) ViewModel.MoveQueueItemDownCommand.Execute(item);
    }

    private void OnQueueRowRightTapped(object sender, RightTappedRoutedEventArgs args)
    {
        if (sender is not Border { DataContext: QueueItem item }) return;
        args.Handled = true;
        var flyout = QueueMenus.ForItem(ViewModel, item);
        flyout.ShowAt((FrameworkElement)sender, args.GetPosition((FrameworkElement)sender));
    }

    private void OnQueueRightTapped(object sender, RightTappedRoutedEventArgs args)
    {
        if (args.Handled) return;
        var flyout = QueueMenus.ForArea(ViewModel);
        flyout.ShowAt(QueueList, args.GetPosition(QueueList));
    }

    private void OnQueueRowPointerEntered(object sender, PointerRoutedEventArgs args)
    {
        if (sender is Border row) SetQueueRowHovered(row, true);
    }

    private void OnQueueRowPointerExited(object sender, PointerRoutedEventArgs args)
    {
        if (sender is Border row) SetQueueRowHovered(row, false);
    }

    private void SetQueueRowHovered(Border row, bool hovered) => queueAnimator?.SetRowHovered(row, hovered);

    private void StartWaveformAnimation() => queueAnimator?.StartWaveform();

    private void StopWaveformAnimation() => queueAnimator?.StopWaveform();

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

    private void OnVideoFitClick(object sender, RoutedEventArgs e)
    {
        ViewModel.ToggleVideoFitCommand.Execute(null);
    }

    // Fit/Fill mode menu is opened by right-click or press-and-hold, so a plain click only toggles.
    private void OnVideoFitRightTapped(object sender, Microsoft.UI.Xaml.Input.RightTappedRoutedEventArgs e)
    {
        VideoFitButton.IsChecked = ViewModel.IsZoomedToFill;
        menus.Aspect.ShowAt(VideoFitButton);
        e.Handled = true;
    }

    private void OnVideoFitHolding(object sender, Microsoft.UI.Xaml.Input.HoldingRoutedEventArgs e)
    {
        if (e.HoldingState != Microsoft.UI.Input.HoldingState.Started) return;
        VideoFitButton.IsChecked = ViewModel.IsZoomedToFill;
        menus.Aspect.ShowAt(VideoFitButton);
        e.Handled = true;
    }

    // ItemClick fires only for user clicks, so the bound current-chapter selection does not seek.
    private void OnChapterClick(object sender, ItemClickEventArgs args)
    {
        if (args.ClickedItem is not ChapterItem chapter) return;
        ViewModel.SeekToChapterAt(chapter.TimeMs);
        ChaptersFlyout.Hide();
    }

    private void OnSkipIntroClick(object sender, RoutedEventArgs args) => ViewModel.SkipIntro();

    private void OnVideoTapped(object sender, TappedRoutedEventArgs args)
    {
        if (!ViewModel.HasMedia || args.OriginalSource is TextBox) return;
        TogglePlayPauseWithOverlay();
        args.Handled = true;
    }

    private void OnVideoDoubleTapped(object sender, DoubleTappedRoutedEventArgs args)
    {
        if (!ViewModel.HasMedia || args.OriginalSource is TextBox) return;
        var x = args.GetPosition(VideoView).X;
        var isLeft = x < VideoView.ActualWidth / 2;
        if (isLeft) ViewModel.SeekBackCommand.Execute(null);
        else ViewModel.SeekForwardCommand.Execute(null);
        ShowTransportOverlay(isLeft ? SeekBackOverlay : SeekForwardOverlay);
        args.Handled = true;
    }

    // Dragging looks around a 360° video; the scroll wheel zooms. Both are ignored for ordinary video.
    private Windows.Foundation.Point? sphericalDragOrigin;

    private void OnSphericalPointerPressed(object sender, PointerRoutedEventArgs args)
    {
        if (!ViewModel.IsSphericalVideo) return;
        sphericalDragOrigin = args.GetCurrentPoint(VideoArea).Position;
        VideoArea.CapturePointer(args.Pointer);
    }

    private void OnSphericalPointerMoved(object sender, PointerRoutedEventArgs args)
    {
        if (sphericalDragOrigin is not { } origin) return;
        var position = args.GetCurrentPoint(VideoArea).Position;
        var fov = ViewModel.SphericalViewState.Fov;
        var yaw = -(position.X - origin.X) * fov / Math.Max(1, VideoArea.ActualWidth);
        var pitch = (position.Y - origin.Y) * fov / Math.Max(1, VideoArea.ActualHeight);
        ViewModel.LookAround(yaw, pitch);
        sphericalDragOrigin = position;
    }

    private void OnSphericalPointerReleased(object sender, PointerRoutedEventArgs args)
    {
        sphericalDragOrigin = null;
        VideoArea.ReleasePointerCaptures();
    }

    private void OnSphericalPointerWheel(object sender, PointerRoutedEventArgs args)
    {
        if (!ViewModel.IsSphericalVideo) return;
        var notches = args.GetCurrentPoint(VideoArea).Properties.MouseWheelDelta / 120.0;
        ViewModel.ZoomSphericalView(-notches * 5);
        args.Handled = true;
    }

    private void TogglePlayPauseWithOverlay()
    {
        ViewModel.TogglePauseCommand.Execute(null);
        PlayPauseOverlayGlyph.Glyph = ViewModel.PlayPauseGlyph;
        ShowTransportOverlay(PlayPauseOverlay);
    }

    // Shows one transport overlay and restarts the auto-hide timer.
    private void ShowTransportOverlay(UIElement overlay)
    {
        HideTransportOverlays(except: overlay);
        overlay.Visibility = Visibility.Visible;
        overlay.Opacity = 1;
        overlayHideTimer.Stop();
        overlayHideTimer.Start();
    }

    private void HideTransportOverlays(UIElement? except = null)
    {
        foreach (var overlay in new UIElement[] { PlayPauseOverlay, SeekBackOverlay, SeekForwardOverlay })
        {
            if (overlay == except || overlay.Visibility != Visibility.Visible) continue;
            HoverAnimation.FadeOut(overlay, () => overlay.Visibility = Visibility.Collapsed);
        }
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

    private void OnWindowPointerPressed(object sender, PointerRoutedEventArgs args)
    {
        RecordInteraction();
        if (ViewModel.HasMedia && args.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Mouse)
        {
            touchControls = true;
            UpdateControls();
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern bool IsChild(IntPtr parent, IntPtr child);

    // Live seeks while dragging are throttled so playback is not flooded with seek requests.
    private static readonly TimeSpan LiveSeekInterval = TimeSpan.FromMilliseconds(500);
    private DateTime lastLiveSeek = DateTime.MinValue;

    private void OnSeekPressed(object sender, PointerRoutedEventArgs args)
    {
        seeking = true;
        lastLiveSeek = DateTime.MinValue;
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
        var ratio = SeekSlider.Maximum > 0 ? Math.Clamp(args.NewValue / SeekSlider.Maximum, 0, 1) : 0;
        SeekChapterBar.Progress = ratio;
        if (!seeking) return;
        UpdateSeekToolTip(SeekThumbInset + ratio * TrackWidth(SeekSlider), args.NewValue);

        var now = DateTime.UtcNow;
        if (now - lastLiveSeek < LiveSeekInterval) return;
        lastLiveSeek = now;
        ViewModel.Seek(args.NewValue);
    }

    private void UpdateSeekToolTipFromPointer(double pointerX)
    {
        if (!ViewModel.HasMedia || !ViewModel.CanSeek || ViewModel.Duration <= 0 || SeekSlider.ActualWidth <= 0)
        {
            HideSeekToolTip();
            return;
        }
        var ratio = Math.Clamp((pointerX - SeekThumbInset) / Math.Max(1, TrackWidth(SeekSlider)), 0, 1);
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

    // Horizontal space the slider reserves at each end for its thumb.
    private const double SeekThumbInset = 10;

    private static double TrackWidth(Slider slider) => Math.Max(0, slider.ActualWidth - 2 * SeekThumbInset);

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
        if (ViewModel.ArtworkVisibility != Visibility.Visible)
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

        // Measure natural info size dynamically instead of relying on fixed width breakpoints
        MusicInfoPanel.Visibility = Visibility.Visible;
        MusicInfoPanel.MaxWidth = 520;
        MusicInfoPanel.Measure(new Windows.Foundation.Size(double.PositiveInfinity, availableH));
        var naturalInfoW = MusicInfoPanel.DesiredSize.Width;

        // Side-by-side needs room for a readable info column, so the layout stacks before the text is squeezed.
        var minSideArt = 130.0;
        var desiredSideInfo = Math.Min(Math.Max(naturalInfoW, 220), Math.Max(220, leftAreaWidth * 0.52));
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

    private void OnLyricsButtonClick(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.IsMusic) return;
        if (!ViewModel.ShowLyrics) HideSettingsPanel();
        ViewModel.ToggleSidebarCommand.Execute(null);
    }

    internal bool ShowSettingsPanel { get; private set; }

    internal void OpenSettingsSidebar()
    {
        if (ShowSettingsPanel) return;
        ShowSettingsPanelExclusive();
    }

    private void ToggleSettingsPanelFromMenu()
    {
        if (ShowSettingsPanel) HideSettingsPanel();
        else ShowSettingsPanelExclusive();
    }

    // Opens a bar control's own flyout when its control is dropped and reached from the options menu.
    private void ShowBarFlyoutFromMenu(TransportControl control)
    {
        if (control == TransportControl.Volume) VolumeFlyout.ShowAt(VolumeButton);
        else if (control == TransportControl.Chapters) ChaptersFlyout.ShowAt(ChaptersButton);
        else if (control == TransportControl.Fit) menus.Aspect.ShowAt(VideoFitButton);
        else if (control == TransportControl.Tracks) menus.Subtitles.ShowAt(TracksButton);
    }

    private void OnShareButtonClick(object sender, RoutedEventArgs e) => _ = menus.ShareCurrent();

    private void OnCastButtonClick(object sender, RoutedEventArgs e) =>
        CastFlyoutHelper.ShowCastFlyout(CastButton, ViewModel);

    private void OnOpenButtonClick(object sender, RoutedEventArgs e) => OpenFilesFlyout.ShowAt(OpenButton);

    private void OnSettingsPanelButtonClick(object sender, RoutedEventArgs e)
    {
        if (ShowSettingsPanel) { HideSettingsPanel(); return; }
        ShowSettingsPanelExclusive();
    }

    // Queue and lyrics share the sidebar with settings, so close them first.
    private void ShowSettingsPanelExclusive()
    {
        if (ViewModel.ShowQueue) ViewModel.ToggleQueueCommand.Execute(null);
        if (ViewModel.ShowLyrics) ViewModel.ToggleSidebarCommand.Execute(null);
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

    internal bool ShowVideoPanel { get; private set; }

    // Video enhancements share the sidebar, so the queue, lyrics and settings pages close first.
    internal void ToggleVideoPanel()
    {
        if (ShowVideoPanel) { HideVideoPanel(); return; }
        if (ViewModel.ShowQueue) ViewModel.ToggleQueueCommand.Execute(null);
        if (ViewModel.ShowLyrics) ViewModel.ToggleSidebarCommand.Execute(null);
        HideSettingsPanel();
        ShowVideoPanel = true;
        if (VideoPanel.Children.Count == 0) VideoPanel.Children.Add(VideoEnhancementsFlyout.CreateContent(ViewModel));
        ShowSidebarPage(VideoPanel);
    }

    private void HideVideoPanel()
    {
        if (!ShowVideoPanel) return;
        ShowVideoPanel = false;
        HideSidebarPage(VideoPanel);
    }

    private SettingsView? settingsPanelView;

    private FrameworkElement? activeSidebarPage;

    // Only one page is shown at a time; the host slides in and out as a unit.
    private void ShowSidebarPage(FrameworkElement page)
    {
        if (activeSidebarPage != null && activeSidebarPage != page) activeSidebarPage.Visibility = Visibility.Collapsed;
        if (page == QueuePanel || page == LyricsPanel) HideSettingsPanel();
        if (page != VideoPanel && ShowVideoPanel) HideVideoPanel();
        activeSidebarPage = page;
        page.Visibility = Visibility.Visible;
        SidebarHost.Visibility = Visibility.Visible;
        // Extension content is measured while the panel was collapsed, so it must be measured again now it is shown.
        if (page == LyricsPanel) foreach (var child in LyricsPanel.Children) child.InvalidateMeasure();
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

    private void AnimatePanelColumn(bool open)
    {
        if (open) sidebarColumn.Open();
        else sidebarColumn.Close();
    }

    private void CollapseClosedPanels()
    {
        if (!ViewModel.ShowLyrics && LyricsPanel.Visibility == Visibility.Visible) LyricsPanel.Visibility = Visibility.Collapsed;
        if (!ViewModel.ShowQueue && QueuePanel.Visibility == Visibility.Visible) QueuePanel.Visibility = Visibility.Collapsed;
        if (!ShowSettingsPanel && !ShowVideoPanel && activeSidebarPage == null) SidebarHost.Visibility = Visibility.Collapsed;
    }

    // The title bar hides on idle, so the docked panels only need to follow their top offset.
    private void UpdateDockedPanelChrome(bool revealed) => sidebarColumn.UpdateChrome(PinnedLyricsMargin(revealed));

    // Mounts the element an extension attached to the sidebar slot. The panel stays empty until an extension provides one.
    private void OnSidebarElementChanged(UIElement? element)
    {
        LyricsPanel.Children.Clear();
        if (element == null) return;
        LyricsPanel.Children.Add(element);
        // The element can arrive after the panel is already open, so it must be measured against the visible panel.
        if (LyricsPanel.Visibility == Visibility.Visible) element.InvalidateMeasure();
    }

    private static Thickness PinnedLyricsMargin(bool revealed) => new(0, revealed ? 48 : 24, 0, 0);

    public static Visibility ToVisibility(bool visible) => visible.ToVisibility();

    public void Dispose()
    {
        timer.Stop();
        hoverTimer.Stop();
        ViewModel.PropertyChanged -= OnViewModelChanged;
        ViewModel.ExtensionsReloaded -= ViewModel.SubscribeExtensionViews;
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
