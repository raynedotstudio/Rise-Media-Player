using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Rise.App.Player.Controls;

// Shared playback seek bar with chapter markers and scrub-to-seek. Hosts show the scrub tooltip from ScrubTooltipRequested.
public sealed partial class SeekBar : UserControl
{
    // Horizontal space the slider reserves at each end for its thumb.
    private const double ThumbInset = 10;

    private readonly SeekScrubState scrub = new();

    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(PlayerViewModel), typeof(SeekBar), new PropertyMetadata(null));

    public SeekBar()
    {
        InitializeComponent();
        Slider.AddHandler(PointerPressedEvent, new PointerEventHandler(OnPressed), true);
        Slider.AddHandler(PointerReleasedEvent, new PointerEventHandler(OnReleased), true);
        Slider.PointerCaptureLost += (_, _) => { scrub.End(); HideTooltip(); };
    }

    // Raised with the slider-relative X and the time under the pointer or thumb. Null milliseconds means hide.
    public event EventHandler<ScrubTooltipEventArgs>? ScrubTooltipRequested;

    public bool IsScrubbing => scrub.IsScrubbing;

    public PlayerViewModel? ViewModel
    {
        get => (PlayerViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    // Slider width available for the track, used by hosts to position the tooltip.
    public double TrackWidth => Math.Max(0, Slider.ActualWidth - 2 * ThumbInset);

    public bool CanShowTooltip => ViewModel is { HasMedia: true, CanSeek: true } && ViewModel.Duration > 0 && Slider.ActualWidth > 0;

    private void OnPressed(object sender, PointerRoutedEventArgs args)
    {
        scrub.Begin();
        RaiseTooltip(args.GetCurrentPoint(Slider).Position.X, Slider.Value);
    }

    private void OnReleased(object sender, PointerRoutedEventArgs args)
    {
        ViewModel?.Seek(Slider.Value);
        scrub.End();
        HideTooltip();
    }

    private void OnPointerEntered(object sender, PointerRoutedEventArgs args) =>
        UpdateTooltipFromPointer(args.GetCurrentPoint(Slider).Position.X);

    private void OnPointerMoved(object sender, PointerRoutedEventArgs args) =>
        UpdateTooltipFromPointer(args.GetCurrentPoint(Slider).Position.X);

    private void OnPointerExited(object sender, PointerRoutedEventArgs args)
    {
        if (!scrub.IsScrubbing) HideTooltip();
    }

    private void OnValueChanged(object sender, RangeBaseValueChangedEventArgs args)
    {
        var ratio = SeekScrubState.SliderRatio(args.NewValue, Slider.Maximum);
        ChapterBar.Progress = ratio;
        if (!scrub.IsScrubbing) return;
        RaiseTooltip(ThumbInset + ratio * TrackWidth, args.NewValue);
        if (scrub.ShouldLiveSeek(DateTime.UtcNow)) ViewModel?.Seek(args.NewValue);
    }

    private void OnKeyUp(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key is VirtualKey.Left or VirtualKey.Right or VirtualKey.Home or VirtualKey.End
            or VirtualKey.PageUp or VirtualKey.PageDown) ViewModel?.Seek(Slider.Value);
    }

    private void UpdateTooltipFromPointer(double pointerX)
    {
        if (!CanShowTooltip)
        {
            HideTooltip();
            return;
        }
        var ratio = SeekScrubState.RatioFromTrackPosition(pointerX - ThumbInset, TrackWidth);
        RaiseTooltip(pointerX, ratio * ViewModel!.Duration);
    }

    private void RaiseTooltip(double sliderX, double milliseconds)
    {
        if (!CanShowTooltip)
        {
            HideTooltip();
            return;
        }
        ScrubTooltipRequested?.Invoke(this, new ScrubTooltipEventArgs(sliderX, milliseconds));
    }

    private void HideTooltip() => ScrubTooltipRequested?.Invoke(this, new ScrubTooltipEventArgs(0, null));
}

public sealed class ScrubTooltipEventArgs(double sliderX, double? milliseconds) : EventArgs
{
    public double SliderX { get; } = sliderX;

    // Null means the tooltip should hide.
    public double? Milliseconds { get; } = milliseconds;
}
