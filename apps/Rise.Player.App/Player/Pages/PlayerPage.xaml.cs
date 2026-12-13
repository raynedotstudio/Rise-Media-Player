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
using System.Windows.Input;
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
    private readonly SeekScrubState scrub = new();
    private bool keyboardControls;
    private bool volumeHoldTriggered;
    private bool transportHoldTriggered;

    // How long a press must last before it counts as a hold, and how often a held transport button repeats.
    private static readonly TimeSpan HoldDelay = TimeSpan.FromMilliseconds(450);
    private static readonly TimeSpan TransportRepeatDelay = TimeSpan.FromMilliseconds(600);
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
        ViewModel.ExtensionsReloaded += OnExtensionsReloaded;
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
        SeekSlider.PointerCaptureLost += (_, _) => { scrub.End(); HideSeekToolTip(); };
        timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(500);
        timer.Tick += (_, _) => { if (!scrub.IsScrubbing) ViewModel.Refresh(); };
        hoverTimer = DispatcherQueue.CreateTimer();
        hoverTimer.Interval = TimeSpan.FromMilliseconds(100);
        hoverTimer.Tick += (_, _) => UpdateHover();
        overlayHideTimer = DispatcherQueue.CreateTimer();
        overlayHideTimer.Interval = TimeSpan.FromMilliseconds(600);
        overlayHideTimer.IsRepeating = false;
        overlayHideTimer.Tick += (_, _) => HideTransportOverlays();
        ViewModel.PropertyChanged += OnViewModelChanged;
        ApplySubtitleOverlayStyle(ViewModel.CurrentSubtitleStyle);
        ViewModel.QueueChanged += (_, _) => OnQueueRefreshed();
        ViewModel.ControlsVisibilityChanged += (_, _) => UpdateControls();
        ViewModel.QueueShuffleChanging += (_, _) => AnimateQueueShuffle();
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
        if (isVideo && ViewModel.QueueAlbumTabSelected)
            QueueTabs.SelectedIndex = 0;
        var visible = PlayerTransportLayout.VisibleControls(controls, MediaAllowedControls(isVideo), QueueHeaderControlSet());
        foreach (var (control, element) in transportElements)
            if (control != TransportControl.Play)
                element.Visibility = ((visible & control) != 0).ToVisibility();
        menus.SetVisibleControls(controls);
    }

    // Controls that the current media state allows. Shuffle and repeat are always allowed; the header and bar decide where they sit.
    private TransportControl MediaAllowedControls(bool isVideo)
    {
        var allowed = TransportControl.Previous | TransportControl.Next | TransportControl.Repeat
            | TransportControl.Shuffle | TransportControl.Time | TransportControl.Settings | TransportControl.Open;
        if (ViewModel.CanSeek) allowed |= TransportControl.SkipBack | TransportControl.SkipForward;
        if (ViewModel.HasChapters) allowed |= TransportControl.Chapters;
        if (ViewModel.CanSetVolume) allowed |= TransportControl.Volume;
        if (ViewModel.HasMultipleFiles) allowed |= TransportControl.Queue;
        if (!isVideo && ViewModel.CanShowSidebar) allowed |= TransportControl.Lyrics;
        if (isVideo && ViewModel.CanShowTracks) allowed |= TransportControl.Tracks;
        if (ViewModel.CanSetVideoFit && !ViewModel.VideoFitsArea(MediaSpace.ActualWidth, MediaSpace.ActualHeight)) allowed |= TransportControl.Fit;
        if (ViewModel.CanFullScreen) allowed |= TransportControl.FullScreen;
        if (ViewModel.CanUseAdvanced) allowed |= TransportControl.Speed;
        if (ViewModel.CanOpenFileLocation) allowed |= TransportControl.Share | TransportControl.OpenFileLocation;
        if (ViewModel.HasMedia) allowed |= TransportControl.Cast;
        return allowed;
    }

    // Shuffle and repeat move into the queue header while the setting is on. Those are the only controls it holds.
    private TransportControl QueueHeaderControlSet() =>
        ViewModel.ShuffleRepeatInQueue ? TransportControl.Shuffle | TransportControl.Repeat : TransportControl.None;

    private void RecordInteraction() => lastInteraction = System.Diagnostics.Stopwatch.GetTimestamp();

    private void UpdateOmbreTheme()
    {
        var light = WindowLayout.ActualTheme == ElementTheme.Light && ViewModel.Properties?.IsVideo != true && !ViewModel.IsVisualising;
        var palette = PlayerThemePalette.Ombre(light);
        TopOmbreStart.Color = ToColor(palette.TopStart);
        TopOmbreEnd.Color = ToColor(palette.TopEnd);
        BottomOmbreStart.Color = ToColor(palette.BottomStart);
        BottomOmbreEnd.Color = ToColor(palette.BottomEnd);
    }

    private static Windows.UI.Color ToColor(ArgbColor color) =>
        Windows.UI.Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue);

    private static void SetSquareSize(FrameworkElement element, double size)
    {
        element.Width = size;
        element.Height = size;
    }

    private void UpdatePanelBackgrounds()
    {
        UpdateOmbreTheme();
        ControlsSurface.Background = null;
        MusicNowPlaying.RequestedTheme = ViewModel.UsesDarkVisualiserOverlay ? ElementTheme.Dark : ElementTheme.Default;
        var transparentVis = ViewModel.HasMedia && ViewModel.Properties?.IsVideo != true && ViewModel.EffectiveTransparentVisualiserBackground;
        VideoArea.Background = transparentVis ? null : new SolidColorBrush(Microsoft.UI.Colors.Black);

        var acrylic = PlayerThemePalette.Visualiser(WindowLayout.ActualTheme == ElementTheme.Light);
        VisualiserAcrylicBrush.TintColor = ToColor(acrylic.Tint);
        VisualiserAcrylicBrush.FallbackColor = ToColor(acrylic.Fallback);
        VisualiserAcrylicBrush.TintOpacity = acrylic.TintOpacity;
        VisualiserAcrylicBrush.TintLuminosityOpacity = acrylic.TintLuminosityOpacity;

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
        var sizes = PlayerArtworkSizing.Calculate(WindowLayout.ActualWidth, WindowLayout.ActualHeight);
        SetSquareSize(MusicArtworkFrame, sizes.Artwork);
        SetSquareSize(MusicArtwork, sizes.Artwork);
        MusicInfoPanel.MaxWidth = sizes.InfoMaxWidth;
        SetSquareSize(CompactArtworkFrame, sizes.CompactArtwork);
        SetSquareSize(CompactArtwork, sizes.CompactArtwork);
        CompactTrackCard.MaxWidth = sizes.CompactCardMaxWidth;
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
        var inside = WindowHoverRules.IsInside(point.X, point.Y, rect.Left, rect.Top, rect.Right, rect.Bottom)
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
        var target = ControlsLiftOffsets.CompactCard(controlsShown, ControlsHeight, ControlsLiftGap);
        if (element.RenderTransform is not TranslateTransform transform)
        {
            transform = new TranslateTransform();
            element.RenderTransform = transform;
        }
        if (Math.Abs(transform.Y - target) < 0.5) return;
        HoverAnimation.AnimateY(element, target);
    }

    private const double ControlsLiftGap = 12;
    private static readonly TimeSpan LeaveGrace = TimeSpan.FromSeconds(2);

    private double ControlsHeight => ControlsSurface.ActualHeight > 0 ? ControlsSurface.ActualHeight : 116;

    private void RevealControlsSurface()
    {
        var animate = ControlsSurface.Visibility != Visibility.Visible || controlsHiding;
        controlsHiding = false;
        ControlsSurface.Visibility = Visibility.Visible;
        ControlsSurface.IsHitTestVisible = true;
        VideoHoverOverlay.Visibility = Visibility.Visible;
        if (!animate) return;
        HoverAnimation.SlideIn(ControlsSurface);
        HoverAnimation.FadeIn(VideoHoverOverlay);
    }

    private void HideControlsSurface()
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

    private void UpdateControls()
    {
        var dismissSeconds = PlayerSettingsStore.Instance.LoadControlsDismissSeconds();
        var reveal = ControlsRevealPolicy.ShouldReveal(new ControlsRevealInput(
            HasMedia: ViewModel.HasMedia,
            IsPlaying: ViewModel.IsPlaying,
            ControlsShowWhenPaused: PlayerSettingsStore.Instance.LoadControlsShowWhenPaused(),
            PointerInside: pointerInside,
            Leaving: !pointerInside && leftTimestamp != 0 && System.Diagnostics.Stopwatch.GetElapsedTime(leftTimestamp) < LeaveGrace,
            Active: dismissSeconds == 0 || System.Diagnostics.Stopwatch.GetElapsedTime(lastInteraction) < TimeSpan.FromSeconds(dismissSeconds),
            KeyboardControls: keyboardControls,
            TouchControls: touchControls,
            KeyboardFocus: keyboardControls && FocusedElement() is Control { FocusState: FocusState.Keyboard },
            OpenFlyouts: openFlyouts,
            Scrubbing: scrub.IsScrubbing,
            ShowProperties: ViewModel.ShowProperties,
            IsBusy: ViewModel.IsBusy,
            HasError: ViewModel.Error.Length > 0));
        var visible = ViewModel.HasMedia && reveal;
        LiftAboveControls(SubtitleOverlay, visible);
        LiftAboveControls(SkipIntroButton, visible);
        switch (ControlsSurfaceRules.Decide(ViewModel.HasMedia, reveal, ControlsSurface.Visibility == Visibility.Visible, controlsHiding))
        {
            case ControlsSurfaceAction.Reveal:
                RevealControlsSurface();
                break;
            case ControlsSurfaceAction.Keep:
                controlsHiding = false;
                VideoHoverOverlay.Visibility = Visibility.Visible;
                break;
            case ControlsSurfaceAction.Hide:
                HideControlsSurface();
                break;
            case ControlsSurfaceAction.Collapse:
                controlsHiding = false;
                ControlsSurface.Visibility = Visibility.Collapsed;
                VideoHoverOverlay.Visibility = Visibility.Collapsed;
                HideSeekToolTip();
                break;
        }
        if (ViewModel.IsVisualising)
        {
            var firstShow = CompactTrackCard.Visibility != Visibility.Visible;
            CompactTrackCard.Visibility = Visibility.Visible;
            var targetY = ControlsLiftOffsets.CompactCard(reveal, ControlsHeight, ControlsLiftGap);
            if (firstShow || ControlsLiftOffsets.ShouldAnimate(targetY, lastCompactTargetY))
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
            var sliderHeight = SeekSlider.ActualHeight > 0 ? SeekSlider.ActualHeight : 32;
            var musicTargetY = ControlsLiftOffsets.MusicCard(reveal, sliderHeight);
            if (ControlsLiftOffsets.ShouldAnimate(musicTargetY, lastMusicShiftY))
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
        var holdTimer = DispatcherQueue.CreateTimer();
        holdTimer.Interval = HoldDelay;
        holdTimer.Tick += (_, _) =>
        {
            holdTimer.Stop();
            volumeHoldTriggered = true;
            ViewModel.ToggleMuteCommand.Execute(null);
            VolumeFlyout.Hide();
        };
        AttachHoldGesture(VolumeButton, holdTimer, () => ViewModel.ToggleMuteCommand.Execute(null), value => volumeHoldTriggered = value);
        VolumeFlyout.Opening += (_, _) =>
        {
            if (!volumeHoldTriggered) return;
            volumeHoldTriggered = false;
            VolumeFlyout.Hide();
        };
    }

    private void InitializeTransportHoldGesture(Button button, ICommand skipCommand, ICommand seekCommand, int direction)
    {
        var holdTimer = DispatcherQueue.CreateTimer();
        holdTimer.Interval = HoldDelay;
        var repeatTimer = DispatcherQueue.CreateTimer();
        repeatTimer.Interval = TransportRepeatDelay;
        holdTimer.Tick += (_, _) =>
        {
            holdTimer.Stop();
            transportHoldTriggered = true;
            seekCommand.Execute(null);
            repeatTimer.Start();
        };
        repeatTimer.Tick += (_, _) => seekCommand.Execute(null);
        AttachHoldGesture(button, holdTimer, () => ViewModel.SeekToChapter(direction), value => transportHoldTriggered = value, repeatTimer);
        button.Click += (_, _) =>
        {
            if (transportHoldTriggered) { transportHoldTriggered = false; return; }
            skipCommand.Execute(null);
        };
    }

    // Shared press/hold/middle-click handling for the volume and transport buttons.
    private void AttachHoldGesture(
        Button button,
        Microsoft.UI.Dispatching.DispatcherQueueTimer holdTimer,
        Action middleClick,
        Action<bool> setTriggered,
        Microsoft.UI.Dispatching.DispatcherQueueTimer? repeatTimer = null)
    {
        void StopTimers()
        {
            holdTimer.Stop();
            repeatTimer?.Stop();
        }
        button.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (e.GetCurrentPoint(button).Properties.IsMiddleButtonPressed)
            {
                setTriggered(true);
                middleClick();
                e.Handled = true;
                return;
            }
            setTriggered(false);
            holdTimer.Start();
        }), true);
        button.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => StopTimers()), true);
        button.PointerExited += (_, _) => StopTimers();
        button.PointerCanceled += (_, _) => StopTimers();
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
            catch (Exception ex)
            {
                // A failed poll is retried on the next tick; the dialog stays open until a drive is found or cancelled.
                AppLog.Append("crash.log", $"Disc poll failed: {ex.Message}");
            }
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

    private void OnQueueTabsSelectionChanged(object sender, SelectionChangedEventArgs args) =>
        ViewModel.QueueAlbumTabSelected = QueueTabs.SelectedIndex == 1 && QueueTabs.Visibility == Visibility.Visible;

    private void OnQueueRefreshed()
    {
        queueAnimator?.OnRefreshed();
    }

    private void AnimateQueueShuffle()
    {
        if (QueuePanel.Visibility != Visibility.Visible || QueueList == null)
        {
            queueAnimator?.CancelShuffle();
            return;
        }
        queueAnimator?.Shuffle(OnQueueRefreshed);
    }

    private void OnRemoveQueueItemClick(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { Tag: QueueItem item }) ViewModel.RemoveQueueItemCommand.Execute(item);
    }

    private void OnQueuePlayPauseClick(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { Tag: QueueItem item }) ViewModel.PlayOrTogglePauseQueueItem(item);
        else ViewModel.PlayOrTogglePauseQueueItem(null);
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
        var (yaw, pitch) = SphericalDrag.Delta(ViewModel.SphericalViewState.Fov, origin.X, origin.Y, position.X, position.Y, VideoArea.ActualWidth, VideoArea.ActualHeight);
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

    private void OnSeekPressed(object sender, PointerRoutedEventArgs args)
    {
        scrub.Begin();
        UpdateSeekToolTip(args.GetCurrentPoint(SeekSlider).Position.X, SeekSlider.Value);
    }

    private void OnSeekReleased(object sender, PointerRoutedEventArgs args)
    {
        ViewModel.Seek(SeekSlider.Value);
        scrub.End();
        HideSeekToolTip();
    }

    private void OnSeekPointerEntered(object sender, PointerRoutedEventArgs args) =>
        UpdateSeekToolTipFromPointer(args.GetCurrentPoint(SeekSlider).Position.X);

    private void OnSeekPointerMoved(object sender, PointerRoutedEventArgs args) =>
        UpdateSeekToolTipFromPointer(args.GetCurrentPoint(SeekSlider).Position.X);

    private void OnSeekPointerExited(object sender, PointerRoutedEventArgs args)
    {
        if (!scrub.IsScrubbing) HideSeekToolTip();
    }

    private void OnSeekValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs args)
    {
        var ratio = SeekScrubState.SliderRatio(args.NewValue, SeekSlider.Maximum);
        SeekChapterBar.Progress = ratio;
        if (!scrub.IsScrubbing) return;
        UpdateSeekToolTip(SeekThumbInset + ratio * TrackWidth(SeekSlider), args.NewValue);
        if (scrub.ShouldLiveSeek(DateTime.UtcNow)) ViewModel.Seek(args.NewValue);
    }

    private bool CanShowSeekToolTip => ViewModel.HasMedia && ViewModel.CanSeek && ViewModel.Duration > 0 && SeekSlider.ActualWidth > 0;

    private void UpdateSeekToolTipFromPointer(double pointerX)
    {
        if (!CanShowSeekToolTip)
        {
            HideSeekToolTip();
            return;
        }
        var ratio = SeekScrubState.RatioFromTrackPosition(pointerX - SeekThumbInset, TrackWidth(SeekSlider));
        UpdateSeekToolTip(pointerX, ratio * ViewModel.Duration);
    }

    private void UpdateSeekToolTip(double sliderX, double milliseconds)
    {
        if (!CanShowSeekToolTip)
        {
            HideSeekToolTip();
            return;
        }
        SeekToolTipText.Text = PlaybackTiming.FormatTime((long)Math.Round(milliseconds));
        SeekToolTip.Visibility = Visibility.Visible;
        SeekToolTip.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        var origin = SeekSlider.TransformToVisual(WindowLayout).TransformPoint(new Windows.Foundation.Point(0, 0));
        var position = SeekToolTipLayout.Place(origin.X, origin.Y, sliderX, SeekToolTip.DesiredSize.Width, SeekToolTip.DesiredSize.Height, WindowLayout.ActualWidth);
        Canvas.SetLeft(SeekToolTip, position.Left);
        Canvas.SetTop(SeekToolTip, position.Top);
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
        if (prev == null || !TrackChangeSlide.ShouldAnimate(prev.Path, next.Path)) return;

        var sameArtwork = prev.AlbumArt != null && next.AlbumArt != null && prev.AlbumArt.SequenceEqual(next.AlbumArt);
        var sameAlbum = string.Equals(prev.Album, next.Album, StringComparison.OrdinalIgnoreCase);
        var sameArtist = string.Equals(prev.Artist, next.Artist, StringComparison.OrdinalIgnoreCase);
        var parts = TrackChangeSlide.Parts(sameArtwork, sameAlbum, sameArtist);
        var offset = TrackChangeSlide.Offset(ViewModel.LastNavigationDirection);

        if (parts.Title) SlideInTrackPart(TrackTitle, offset);
        if (parts.Artwork) SlideInTrackPart(MusicArtworkFrame, offset);
        if (parts.Album) SlideInTrackPart(TrackAlbum, offset);
        if (parts.Artist) SlideInTrackPart(TrackArtist, offset);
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

        var winW = Root.ActualWidth > 0 ? Root.ActualWidth : (WindowLayout.ActualWidth > 0 ? WindowLayout.ActualWidth : 1000);
        var winH = WindowLayout.ActualHeight > 0 ? WindowLayout.ActualHeight : 700;
        var leftAreaWidth = Math.Max(96, winW - 48);
        var controlsH = ControlsSurface.Visibility == Visibility.Visible
            ? (ControlsSurface.ActualHeight > 0 ? ControlsSurface.ActualHeight : 116)
            : 24;
        var availableH = Math.Max(96, winH - controlsH - 64);

        MusicInfoPanel.Visibility = Visibility.Visible;
        MusicInfoPanel.MaxWidth = 520;
        MusicInfoPanel.Measure(new Windows.Foundation.Size(double.PositiveInfinity, availableH));
        var naturalInfoWidth = MusicInfoPanel.DesiredSize.Width;
        MusicInfoPanel.MaxWidth = leftAreaWidth;
        MusicInfoPanel.Measure(new Windows.Foundation.Size(leftAreaWidth, availableH));
        var stackedInfoHeight = MusicInfoPanel.DesiredSize.Height;

        var layout = MusicNowPlayingLayout.Calculate(leftAreaWidth, availableH, naturalInfoWidth, stackedInfoHeight);
        ApplyMusicNowPlayingLayout(layout);

        const double targetX = 0;
        if (Math.Abs(targetX - lastMusicShiftX) > 0.5)
        {
            lastMusicShiftX = targetX;
            HoverAnimation.AnimateX(MusicNowPlaying, targetX, 260);
        }
    }

    private void ApplyMusicNowPlayingLayout(MusicNowPlayingLayoutResult layout)
    {
        SetSquareSize(MusicArtworkFrame, layout.ArtworkSize);
        SetSquareSize(MusicArtwork, layout.ArtworkSize);
        MusicNowPlaying.ColumnSpacing = layout.ColumnSpacing;
        MusicNowPlaying.RowSpacing = layout.RowSpacing;
        MusicInfoPanel.MaxWidth = layout.InfoMaxWidth;

        var alignment = layout.Placement == MusicInfoPlacement.Beside ? TextAlignment.Left : TextAlignment.Center;
        TrackTitle.TextAlignment = alignment;
        TrackAlbum.TextAlignment = alignment;
        TrackArtist.TextAlignment = alignment;

        switch (layout.Placement)
        {
            case MusicInfoPlacement.Beside:
                Grid.SetRow(MusicInfoPanel, 0);
                Grid.SetColumn(MusicInfoPanel, 1);
                MusicInfoPanel.Visibility = Visibility.Visible;
                MusicInfoPanel.HorizontalAlignment = HorizontalAlignment.Left;
                break;
            case MusicInfoPlacement.Below:
                Grid.SetRow(MusicInfoPanel, 1);
                Grid.SetColumn(MusicInfoPanel, 0);
                MusicInfoPanel.Visibility = Visibility.Visible;
                MusicInfoPanel.HorizontalAlignment = HorizontalAlignment.Center;
                break;
            default:
                MusicInfoPanel.Visibility = Visibility.Collapsed;
                break;
        }
        ToolTipService.SetToolTip(MusicArtworkFrame, layout.Placement == MusicInfoPlacement.ArtworkOnly ? TrackTooltip() : null);
    }

    private string? TrackTooltip()
    {
        var props = ViewModel.Properties;
        if (props == null) return null;
        var tip = string.Join("\n", new[] { props.Title, props.Album, props.Artist }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return string.IsNullOrWhiteSpace(tip) ? null : tip;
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

    private void OnExtensionsReloaded() => DispatcherQueue.TryEnqueue(menus.RebuildExtensionItems);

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
        ViewModel.ExtensionsReloaded -= OnExtensionsReloaded;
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
