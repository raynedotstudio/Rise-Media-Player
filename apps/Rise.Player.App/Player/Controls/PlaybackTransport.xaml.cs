using System;
using System.Collections.Generic;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Rise.App.Player.Services;

namespace Rise.App.Player.Controls;

// Shared transport row for the full player and the mini bar.
public sealed partial class PlaybackTransport : UserControl
{
    private const int HoldDelayMs = 500;

    private readonly Dictionary<TransportControl, UIElement> elements = new();
    private readonly Dictionary<TransportControl, double> widths = new();
    private readonly Dictionary<TransportSection, StackPanel> sections = new();
    private DispatcherQueueTimer? volumeHoldTimer;
    private bool volumeHoldTriggered;
    private bool holdGesturesAttached;

    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(PlayerViewModel), typeof(PlaybackTransport), new PropertyMetadata(null, OnViewModelChanged));

    public static readonly DependencyProperty ModeProperty = DependencyProperty.Register(
        nameof(Mode), typeof(TransportMode), typeof(PlaybackTransport), new PropertyMetadata(TransportMode.Full, OnModeChanged));

    public PlaybackTransport()
    {
        InitializeComponent();
        elements[TransportControl.Play] = PlayPauseButton;
        elements[TransportControl.SkipBack] = SkipBackButton;
        elements[TransportControl.Previous] = PreviousButton;
        elements[TransportControl.Next] = NextButton;
        elements[TransportControl.SkipForward] = SkipForwardButton;
        elements[TransportControl.Chapters] = ChaptersButton;
        elements[TransportControl.Time] = TimeInformation;
        elements[TransportControl.Volume] = VolumeButton;
        elements[TransportControl.Tracks] = TracksButton;
        elements[TransportControl.Lyrics] = LyricsButton;
        LyricsButton.ContextFlyout = LyricsFontMenu.Create();
        elements[TransportControl.Queue] = QueueButton;
        elements[TransportControl.Fit] = VideoFitButton;
        elements[TransportControl.FullScreen] = FullScreenButton;
        elements[TransportControl.Settings] = SettingsPanelButton;
        elements[TransportControl.Speed] = SpeedButton;
        elements[TransportControl.Share] = ShareButton;
        elements[TransportControl.Cast] = CastButton;
        elements[TransportControl.Open] = OpenButton;
        elements[TransportControl.OpenFileLocation] = OpenFileLocationButton;
        elements[TransportControl.Shuffle] = ShuffleButton;
        elements[TransportControl.Repeat] = this.RepeatButton;

        sections[TransportSection.Left] = LeftTransportSection;
        sections[TransportSection.Center] = CenterTransportSection;
        sections[TransportSection.Right] = RightTransportSection;

        ApplyMode();
        TransportRow.SizeChanged += (_, _) => RefreshLayout();
        TransportRow.Loaded += (_, _) => RefreshLayout();
        VolumeButton.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnVolumePointerPressed), true);
        VolumeButton.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnVolumePointerStopped), true);
        VolumeButton.PointerExited += (_, _) => volumeHoldTimer?.Stop();
        VolumeButton.PointerCanceled += (_, _) => volumeHoldTimer?.Stop();
        VolumeFlyout.Opening += OnVolumeFlyoutOpening;
    }

    // Raised when a page-only action is requested. The page owns the handler, so the control stays free of page state.
    public event EventHandler? SettingsRequested;
    public event EventHandler? LyricsRequested;
    public event EventHandler? ShareRequested;
    public event EventHandler? CastRequested;
    public event EventHandler? OpenRequested;
    public event EventHandler? VideoFitMenuRequested;
    public event EventHandler? QueueRequested;

    public PlayerViewModel? ViewModel
    {
        get => (PlayerViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    // Menu flyouts owned by the host. The control anchors them to its buttons.
    internal PlayerMenus? Menus
    {
        get => menus;
        set
        {
            menus = value;
            OptionsButton.Flyout = value?.Options;
            TracksButton.Flyout = value?.Subtitles;
        }
    }

    private PlayerMenus? menus;

    private static void OnViewModelChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var control = (PlaybackTransport)sender;
        if (args.OldValue is PlayerViewModel oldModel) oldModel.TransportLayoutChanged -= control.OnTransportLayoutChanged;
        if (args.NewValue is PlayerViewModel newModel)
        {
            newModel.TransportLayoutChanged += control.OnTransportLayoutChanged;
            if (!control.holdGesturesAttached)
            {
                TransportHoldGesture.Attach(control.PreviousButton, newModel, -1);
                TransportHoldGesture.Attach(control.NextButton, newModel, 1);
                control.holdGesturesAttached = true;
            }
        }
        control.RefreshLayout();
    }

    // Mini shows the same controls at about the size of normal buttons. Visual state drives the size change.
    public TransportMode Mode
    {
        get => (TransportMode)GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    private static void OnModeChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var control = (PlaybackTransport)sender;
        control.ApplyMode();
        control.RefreshLayout();
    }

    private void ApplyMode() =>
        VisualStateManager.GoToState(this, Mode == TransportMode.Mini ? "MiniState" : "FullState", useTransitions: false);

    private void OnTransportLayoutChanged(object? sender, EventArgs args) => RefreshLayout();

    private void RefreshLayout()
    {
        if (ViewModel is null || TransportRow.ActualWidth <= 0) return;
        ArrangeItems();
        MeasureVisible();
        var isVideo = ViewModel.Properties?.IsVideo == true;
        var controls = PlayerTransportLayout.Calculate(TransportRow.ActualWidth, widths, OuterWidth(OptionsButton), isVideo,
            ViewModel.TransportLayout, ViewModel.TimeOnSeekBar, ViewModel.ShuffleRepeatInQueue);
        var visible = PlayerTransportLayout.VisibleControls(controls, AllowedControls(isVideo), QueueHeaderControlSet());
        foreach (var (control, element) in elements)
            if (control != TransportControl.Play)
                element.Visibility = ((visible & control) != 0 && !(control == TransportControl.Time && ViewModel.TimeOnSeekBar)).ToVisibility();
        Menus?.SetVisibleControls(controls);
    }

    // Moves each control into its section. Shuffle and repeat leave the bar while they live in the queue header.
    private void ArrangeItems()
    {
        foreach (var panel in sections.Values) panel.Children.Clear();
        foreach (var (section, panel) in sections)
            foreach (var control in ViewModel!.TransportLayout.Items(section))
                if (control is not (TransportControl.Shuffle or TransportControl.Repeat) || !ViewModel.ShuffleRepeatInQueue)
                    panel.Children.Add(elements[control]);
        RightTransportSection.Children.Add(OptionsButton);
    }

    private void MeasureVisible()
    {
        foreach (var (control, element) in elements)
            if (element.Visibility == Visibility.Visible) widths[control] = OuterWidth(element);
    }

    private static double OuterWidth(UIElement element) =>
        element.DesiredSize.Width + (element is FrameworkElement framework ? framework.Margin.Left + framework.Margin.Right : 0);

    // Controls the current media state allows. Shuffle and repeat are always allowed; the bar or queue header places them.
    private TransportControl AllowedControls(bool isVideo)
    {
        var model = ViewModel!;
        var allowed = TransportControl.Previous | TransportControl.Next | TransportControl.Repeat
            | TransportControl.Shuffle | TransportControl.Time | TransportControl.Settings | TransportControl.Open;
        if (model.CanSeek) allowed |= TransportControl.SkipBack | TransportControl.SkipForward;
        if (model.HasChapters) allowed |= TransportControl.Chapters;
        if (model.CanSetVolume) allowed |= TransportControl.Volume;
        if (model.HasMultipleFiles) allowed |= TransportControl.Queue;
        if (!isVideo && model.CanShowSidebar) allowed |= TransportControl.Lyrics;
        if (isVideo && model.CanShowTracks) allowed |= TransportControl.Tracks;
        if (model.CanSetVideoFit) allowed |= TransportControl.Fit;
        if (model.CanFullScreen) allowed |= TransportControl.FullScreen;
        if (model.CanUseAdvanced) allowed |= TransportControl.Speed;
        if (model.CanOpenFileLocation) allowed |= TransportControl.Share | TransportControl.OpenFileLocation;
        if (model.HasMedia) allowed |= TransportControl.Cast;
        return allowed;
    }

    private TransportControl QueueHeaderControlSet() =>
        ViewModel!.ShuffleRepeatInQueue ? TransportControl.Shuffle | TransportControl.Repeat : TransportControl.None;

    private void OnChapterClick(object sender, ItemClickEventArgs args)
    {
        if (args.ClickedItem is not ChapterItem chapter || ViewModel is null) return;
        ViewModel.SeekToChapterAt(chapter.TimeMs);
        ChaptersFlyout.Hide();
    }

    private void OnSettingsPanelButtonClick(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke(this, EventArgs.Empty);

    private void OnLyricsButtonClick(object sender, RoutedEventArgs e) => LyricsRequested?.Invoke(this, EventArgs.Empty);

    private void OnQueueButtonClick(object sender, RoutedEventArgs e) => QueueRequested?.Invoke(this, EventArgs.Empty);

    private void OnShareButtonClick(object sender, RoutedEventArgs e) => ShareRequested?.Invoke(this, EventArgs.Empty);

    private void OnCastButtonClick(object sender, RoutedEventArgs e) => CastRequested?.Invoke(this, EventArgs.Empty);

    private void OnOpenButtonClick(object sender, RoutedEventArgs e) => OpenRequested?.Invoke(this, EventArgs.Empty);

    private void OnVideoFitClick(object sender, RoutedEventArgs e) => ViewModel?.ToggleVideoFitCommand.Execute(null);

    // Fit/Fill mode menu opens on right-click or press-and-hold, so a plain click only toggles.
    private void OnVideoFitRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        VideoFitMenuRequested?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    private void OnVideoFitHolding(object sender, HoldingRoutedEventArgs e)
    {
        if (e.HoldingState != Microsoft.UI.Input.HoldingState.Started) return;
        VideoFitMenuRequested?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    // Shows a hover scale on the play button, matching the previous main-player behaviour.
    private void OnPlayPauseHoverChanged(object sender, PointerRoutedEventArgs args)
    {
        var target = PlayPauseButton.IsPointerOver ? 1.12 : 1.0;
        var ease = new ElasticEase { EasingMode = EasingMode.EaseOut, Oscillations = 2, Springiness = 6 };
        var duration = new Duration(TimeSpan.FromMilliseconds(600));
        var storyboard = new Storyboard();
        foreach (var property in new[] { "ScaleX", "ScaleY" })
        {
            var animation = new DoubleAnimation { To = target, Duration = duration, EasingFunction = ease };
            Storyboard.SetTarget(animation, PlayPauseScale);
            Storyboard.SetTargetProperty(animation, property);
            storyboard.Children.Add(animation);
        }
        storyboard.Begin();
    }

    // Press-and-hold mutes; a plain click opens the volume flyout. Middle-click mutes immediately.
    private void OnVolumePointerPressed(object sender, PointerRoutedEventArgs args)
    {
        if (args.GetCurrentPoint(VolumeButton).Properties.IsMiddleButtonPressed)
        {
            volumeHoldTriggered = true;
            ViewModel?.ToggleMuteCommand.Execute(null);
            args.Handled = true;
            return;
        }
        volumeHoldTriggered = false;
        volumeHoldTimer ??= CreateVolumeHoldTimer();
        volumeHoldTimer.Start();
    }

    private void OnVolumePointerStopped(object sender, PointerRoutedEventArgs args) => volumeHoldTimer?.Stop();

    private DispatcherQueueTimer CreateVolumeHoldTimer()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(HoldDelayMs);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            volumeHoldTriggered = true;
            ViewModel?.ToggleMuteCommand.Execute(null);
            VolumeFlyout.Hide();
        };
        return timer;
    }

    private void OnVolumeFlyoutOpening(object? sender, object e)
    {
        if (!volumeHoldTriggered) return;
        volumeHoldTriggered = false;
        VolumeFlyout.Hide();
    }

    public void HideFlyouts()
    {
        VolumeFlyout.Hide();
        ChaptersFlyout.Hide();
    }

    public void ShowVolumeFlyout() => VolumeFlyout.ShowAt(VolumeButton);

    public void ShowChaptersFlyout() => ChaptersFlyout.ShowAt(ChaptersButton);

    public void OpenOptionsMenu() => OptionsButton.Flyout?.ShowAt(OptionsButton);

    public void ShowVideoFitMenu(FlyoutBase flyout)
    {
        VideoFitButton.IsChecked = ViewModel?.IsZoomedToFill ?? false;
        flyout.ShowAt(VideoFitButton);
    }

    public void SetSettingsChecked(bool isChecked) => SettingsPanelButton.IsChecked = isChecked;

    public AppBarButton OptionsButtonAnchor => OptionsButton;

    public AppBarButton CastAnchor => CastButton;

    public AppBarButton OpenAnchor => OpenButton;

    public ToggleButton VideoFitAnchor => VideoFitButton;

    public AppBarButton TracksAnchor => TracksButton;

    public void FocusPlayPause() => PlayPauseButton.Focus(FocusState.Keyboard);
}
