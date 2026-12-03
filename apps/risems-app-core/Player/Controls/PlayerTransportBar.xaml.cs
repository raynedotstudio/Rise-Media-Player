using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System;
using System.ComponentModel;
using Windows.System;

namespace Rise.App.Player;

public sealed partial class PlayerTransportBar : UserControl
{
    public PlayerViewModel? ViewModel { get; private set; }
    public bool IsMiniBar { get; set; }
    public bool IsSeeking { get; private set; }
    public Action? QueueAction { get; set; }
    private PlayerLayoutMode? lastAppliedLayout;
    private PlayerMenus? miniBarMenus;
    private DispatcherTimer? volumeHoldTimer;
    private bool volumeHoldTriggered;

    private void OnPlayPauseHoverChanged(object sender, PointerRoutedEventArgs args)
    {
        if (sender is not Button button || button.RenderTransform is not Microsoft.UI.Xaml.Media.ScaleTransform scale) return;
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

    public PlayerTransportBar()
    {
        InitializeComponent();
        SeekSlider.AddHandler(PointerPressedEvent, new PointerEventHandler(OnSeekPressed), true);
        SeekSlider.AddHandler(PointerReleasedEvent, new PointerEventHandler(OnSeekReleased), true);
        SeekSlider.PointerCaptureLost += (_, _) =>
        {
            if (IsSeeking)
            {
                ViewModel?.Seek(SeekSlider.Value);
                IsSeeking = false;
            }
        };
        TransportRow.SizeChanged += (_, _) => UpdateLayoutState();
        Loaded += (_, _) => { Bindings.Update(); UpdateLayoutState(); };

        volumeHoldTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        volumeHoldTimer.Tick += (_, _) =>
        {
            volumeHoldTimer.Stop();
            volumeHoldTriggered = true;
            ViewModel?.ToggleMuteCommand.Execute(null);
            VolumeFlyout.Hide();
        };
        VolumeButton.AddHandler(PointerPressedEvent, new PointerEventHandler(OnVolumeButtonPointerPressed), true);
        VolumeButton.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => volumeHoldTimer?.Stop()), true);
        VolumeButton.PointerExited += (_, _) => volumeHoldTimer?.Stop();
        VolumeButton.PointerCanceled += (_, _) => volumeHoldTimer?.Stop();
        VolumeFlyout.Opening += (_, _) =>
        {
            if (volumeHoldTriggered)
            {
                volumeHoldTriggered = false;
                VolumeFlyout.Hide();
            }
        };
    }

    private void OnVolumeButtonPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.GetCurrentPoint(VolumeButton).Properties.IsMiddleButtonPressed)
        {
            volumeHoldTriggered = true;
            ViewModel?.ToggleMuteCommand.Execute(null);
            e.Handled = true;
            return;
        }
        volumeHoldTriggered = false;
        volumeHoldTimer?.Start();
    }

    public void Initialize(PlayerViewModel viewModel, bool isMiniBar = false, Action? queueAction = null)
    {
        if (ViewModel != null)
        {
            ViewModel.PropertyChanged -= OnViewModelChanged;
        }
        ViewModel = viewModel;
        IsMiniBar = isMiniBar;
        QueueAction = queueAction;
        if (isMiniBar)
        {
            miniBarMenus?.Dispose();
            miniBarMenus = new PlayerMenus(viewModel, IntPtr.Zero);
            OptionsButton.Flyout = miniBarMenus.Options;
        }
        ViewModel.PropertyChanged += OnViewModelChanged;
        Bindings.Update();
        SyncPosition();
        UpdateLayoutState();
    }

    public void SetWmpLeftElement(UIElement? element)
    {
        WmpLeftSlot.Content = element;
        WmpLeftSlot.Visibility = element != null ? Visibility.Visible : Visibility.Collapsed;
        UpdateLayoutState();
    }

    public void SetDefaultCenterElement(UIElement? element)
    {
        DefaultCenterSlot.Content = element;
        DefaultCenterSlot.Visibility = element != null ? Visibility.Visible : Visibility.Collapsed;
        lastAppliedLayout = null;
        UpdateLayoutState();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerViewModel.Position))
        {
            SyncPosition();
            return;
        }

        Bindings.Update();

        if (e.PropertyName is nameof(PlayerViewModel.LayoutMode)
            or nameof(PlayerViewModel.Properties)
            or nameof(PlayerViewModel.HasPrevious)
            or nameof(PlayerViewModel.HasNext)
            or nameof(PlayerViewModel.HasMultipleFiles)
            or nameof(PlayerViewModel.CanSeek)
            or nameof(PlayerViewModel.CanSetVolume)
            or nameof(PlayerViewModel.CanRepeat)
            or nameof(PlayerViewModel.CanShuffle)
            or nameof(PlayerViewModel.IsMusic))
        {
            UpdateLayoutState();
        }
    }

    private void SyncPosition()
    {
        if (ViewModel == null || IsSeeking) return;
        double max = ViewModel.Duration > 0 ? ViewModel.Duration : 1;
        if (Math.Abs(SeekSlider.Maximum - max) > 0.5)
            SeekSlider.Maximum = max;
        SeekSlider.Value = Math.Clamp(ViewModel.Position, 0, max);
    }

    private void ApplyPlayerLayout()
    {
        if (ViewModel == null || lastAppliedLayout == ViewModel.LayoutMode) return;
        lastAppliedLayout = ViewModel.LayoutMode;
        TransportControls.Children.Clear();
        CenterTransportControls.Children.Clear();
        SecondaryControls.Children.Clear();

        if (ViewModel.LayoutMode == PlayerLayoutMode.WindowsMediaPlayer)
        {
            LeftTransportColumn.Width = new GridLength(1, GridUnitType.Star);
            CenterTransportColumn.Width = GridLength.Auto;
            RightTransportColumn.Width = new GridLength(1, GridUnitType.Star);
            TransportControls.Visibility = Visibility.Collapsed;
            CenterTransportControls.Visibility = Visibility.Visible;
            SecondaryControls.HorizontalAlignment = HorizontalAlignment.Right;

            foreach (UIElement e in new UIElement[] { ShuffleButton, SkipBackButton, PreviousButton, PlayPauseButton, NextButton, SkipForwardButton, RepeatButton })
                CenterTransportControls.Children.Add(e);
            foreach (UIElement e in new UIElement[] { VolumeButton, QueueButton, OptionsButton })
                SecondaryControls.Children.Add(e);
        }
        else
        {
            LeftTransportColumn.Width = (IsMiniBar && DefaultCenterSlot.Content != null)
                ? new GridLength(1, GridUnitType.Star)
                : GridLength.Auto;
            CenterTransportColumn.Width = (IsMiniBar && DefaultCenterSlot.Content != null)
                ? GridLength.Auto
                : new GridLength(1, GridUnitType.Star);
            RightTransportColumn.Width = (IsMiniBar && DefaultCenterSlot.Content != null)
                ? new GridLength(1, GridUnitType.Star)
                : GridLength.Auto;
            TransportControls.Visibility = Visibility.Visible;
            CenterTransportControls.Visibility = Visibility.Collapsed;
            SecondaryControls.HorizontalAlignment = (IsMiniBar && DefaultCenterSlot.Content != null)
                ? HorizontalAlignment.Right
                : HorizontalAlignment.Left;

            foreach (UIElement e in new UIElement[] { PlayPauseButton, SkipBackButton, PreviousButton, NextButton, SkipForwardButton, TimeInformation })
                TransportControls.Children.Add(e);
            foreach (UIElement e in new UIElement[] { VolumeButton, RepeatButton, QueueButton, ShuffleButton, OptionsButton })
                SecondaryControls.Children.Add(e);
        }
    }

    public void UpdateLayoutState()
    {
        if (ViewModel == null) return;
        ApplyPlayerLayout();
        SliderRow.Visibility = IsMiniBar ? Visibility.Collapsed : Visibility.Visible;
        OptionsButton.Visibility = IsMiniBar && ViewModel.HasMedia ? Visibility.Visible : Visibility.Collapsed;
        var isWmp = ViewModel.LayoutMode == PlayerLayoutMode.WindowsMediaPlayer;
        WmpCurrentTime.Visibility = Visibility.Visible;
        WmpTotalTime.Visibility = Visibility.Visible;
        WmpLeftContainer.Visibility = (!IsMiniBar && isWmp) ? Visibility.Visible : Visibility.Collapsed;
        var isVideo = ViewModel.Properties?.IsVideo == true;
        var time = (FrameworkElement)TimeInformation.Children[0];
        time.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        var available = Math.Max(0, ActualWidth > 0 ? ActualWidth : 600);
        var controls = PlayerTransportLayout.Calculate(available, time.DesiredSize.Width, isVideo, isWmp);

        if (isWmp)
        {
            LeftTransportColumn.Width = new GridLength(1, GridUnitType.Star);
            CenterTransportColumn.Width = GridLength.Auto;
            RightTransportColumn.Width = new GridLength(1, GridUnitType.Star);

            double centerW = 48;
            if ((controls & TransportControl.Previous) != 0 && ViewModel.HasPrevious) centerW += 44;
            if ((controls & TransportControl.Next) != 0 && ViewModel.HasNext) centerW += 44;
            if ((controls & TransportControl.Shuffle) != 0) centerW += 40;
            if ((controls & TransportControl.Repeat) != 0) centerW += 40;
            if ((controls & TransportControl.SkipBack) != 0 && isVideo && ViewModel.CanSeek) centerW += 40;
            if ((controls & TransportControl.SkipForward) != 0 && isVideo && ViewModel.CanSeek) centerW += 40;

            double leftExtra = WmpLeftSlot.Content != null ? 66 : 0;
            var sideBudget = Math.Max(0, (available - centerW) * 0.5 - 12 - leftExtra);
            if (sideBudget < 60)
            {
                WmpTrackInfo.Visibility = Visibility.Collapsed;
            }
            else
            {
                WmpTrackInfo.Visibility = Visibility.Visible;
                WmpTrackInfo.MaxWidth = sideBudget;

                var hasArtist = !string.IsNullOrWhiteSpace(ViewModel.Properties?.Artist);
                var hasAlbum = !string.IsNullOrWhiteSpace(ViewModel.Properties?.Album);
                var showArtist = hasArtist && sideBudget >= 120;
                var showAlbum = hasAlbum && sideBudget >= 180;
                WmpSubInfo.Visibility = ViewModel.IsMusic && (showArtist || showAlbum) ? Visibility.Visible : Visibility.Collapsed;
                WmpArtistText.Visibility = showArtist ? Visibility.Visible : Visibility.Collapsed;
                WmpAlbumText.Visibility = showAlbum ? Visibility.Visible : Visibility.Collapsed;
                WmpDotText.Visibility = showArtist && showAlbum ? Visibility.Visible : Visibility.Collapsed;
            }
        }
        else
        {
            WmpTrackInfo.Visibility = Visibility.Collapsed;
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
            (QueueButton, TransportControl.Queue, IsMiniBar ? ViewModel.HasMedia : ViewModel.HasMultipleFiles),
            (ShuffleButton, TransportControl.Shuffle, true)
        })
        {
            element.Visibility = (controls & control) != 0 && isAvailable ? Visibility.Visible : Visibility.Collapsed;
        }
        RepeatStrikeLine.Visibility = (!ViewModel.CanRepeat || !ViewModel.IsRepeating) ? Visibility.Visible : Visibility.Collapsed;
        ShuffleStrikeLine.Visibility = (!ViewModel.CanShuffle || !ViewModel.IsShuffling) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSeekPressed(object sender, PointerRoutedEventArgs args)
    {
        IsSeeking = true;
    }

    private void OnSeekReleased(object sender, PointerRoutedEventArgs args)
    {
        ViewModel?.Seek(SeekSlider.Value);
        IsSeeking = false;
    }

    private void OnSeekValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs args)
    {
        if (!IsSeeking) return;
        ViewModel?.Seek(args.NewValue);
    }

    private void OnSeekKeyUp(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key is VirtualKey.Left or VirtualKey.Right or VirtualKey.Home or VirtualKey.End
            or VirtualKey.PageUp or VirtualKey.PageDown)
        {
            ViewModel?.Seek(SeekSlider.Value);
        }
    }

    public void OpenQueueFlyout() => OnQueueButtonClick(QueueButton, new RoutedEventArgs());

    private void OnQueueButtonClick(object sender, RoutedEventArgs e)
    {
        if (QueueAction != null)
        {
            QueueAction();
        }
        else
        {
            ViewModel?.ToggleQueueCommand.Execute(null);
        }
    }
}
