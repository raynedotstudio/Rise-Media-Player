using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using System;
using System.Linq;

namespace Rise.App.Player;

// Animates the queue list and drives the playing-track waveform and row hover visuals.
internal sealed class QueueListAnimator
{
    private static readonly TimeSpan ShuffleOutDuration = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan ShuffleInDuration = TimeSpan.FromMilliseconds(160);

    private readonly ListView list;
    private readonly Func<string> playPauseGlyph;
    private readonly DispatcherTimer waveformTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly DispatcherQueueTimer shuffleTimer;
    private double wavePhase;
    private bool pendingShuffleIn;

    public QueueListAnimator(ListView list, DispatcherQueue dispatcher, Func<string> playPauseGlyph)
    {
        this.list = list;
        this.playPauseGlyph = playPauseGlyph;
        waveformTimer.Tick += OnWaveformTick;
        shuffleTimer = dispatcher.CreateTimer();
        shuffleTimer.Interval = ShuffleOutDuration;
        shuffleTimer.IsRepeating = false;
    }

    // Fades the list out, then refreshes it and slides it back in once the new items are bound.
    public void Shuffle(Action refresh)
    {
        pendingShuffleIn = true;
        Run(0, 1, 0, 12, ShuffleOutDuration);
        shuffleTimer.Tick -= OnShuffleRefresh;
        shuffleTimer.Tick += OnShuffleRefresh;
        shuffleRefresh = refresh;
        shuffleTimer.Start();
    }

    private Action? shuffleRefresh;

    private void OnShuffleRefresh(DispatcherQueueTimer sender, object args)
    {
        sender.Stop();
        shuffleRefresh?.Invoke();
    }

    // Called after the list is re-bound; plays the slide-in only when a shuffle is in flight.
    public void OnRefreshed()
    {
        if (!pendingShuffleIn) return;
        pendingShuffleIn = false;
        Run(0, 1, -12, 0, ShuffleInDuration);
    }

    public void CancelShuffle() => pendingShuffleIn = false;

    public void StartWaveform()
    {
        if (waveformTimer.IsEnabled) return;
        waveformTimer.Start();
    }

    public void StopWaveform() => waveformTimer.Stop();

    private void Run(double fromOpacity, double toOpacity, double fromY, double toY, TimeSpan duration)
    {
        var translate = list.RenderTransform as TranslateTransform;
        if (translate is null)
        {
            translate = new TranslateTransform();
            list.RenderTransform = translate;
        }
        var storyboard = new Storyboard();
        var opacity = new DoubleAnimation { From = fromOpacity, To = toOpacity, Duration = duration, EnableDependentAnimation = true };
        Storyboard.SetTarget(opacity, list);
        Storyboard.SetTargetProperty(opacity, "Opacity");
        var slide = new DoubleAnimation { From = fromY, To = toY, Duration = duration, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
        Storyboard.SetTarget(slide, translate);
        Storyboard.SetTargetProperty(slide, "Y");
        storyboard.Children.Add(opacity);
        storyboard.Children.Add(slide);
        storyboard.Begin();
    }

    // Shows or hides the row's action buttons and waveform as the pointer enters or leaves.
    public void SetRowHovered(Border row, bool hovered)
    {
        var isCurrent = row.DataContext is QueueItem { IsCurrent: true };
        var host = FindDescendant<Grid>(row, g => g.Name == "WaveformHost");
        if (host is not null)
        {
            foreach (var bar in host.Children.OfType<Rectangle>())
                bar.Visibility = hovered || !isCurrent ? Visibility.Collapsed : Visibility.Visible;
            if (FindDescendant<Button>(row, b => b.Name == "QueuePlayPauseButton") is { } button)
            {
                button.Tag = row.DataContext;
                button.Visibility = hovered.ToVisibility();
                if (FindDescendant<FontIcon>(button, i => i.Name == "QueuePlayPauseIcon") is { } icon)
                {
                    icon.Glyph = isCurrent ? playPauseGlyph() : "\uE768";
                    icon.FontSize = 18;
                }
                button.Width = 40;
                button.Height = 40;
            }
        }
        if (FindDescendant<StackPanel>(row, p => p.Name == "QueueMoveButtons") is { } moves) moves.Opacity = hovered ? 1 : 0;
        if (FindDescendant<Button>(row, b => b.Name == "QueueRemoveButton") is { } remove) remove.Opacity = hovered ? 1 : 0;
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
        foreach (var item in list.Items)
        {
            if (list.ContainerFromItem(item) is not ListViewItem container) continue;
            var host = FindDescendant<Grid>(container, g => g.Name == "WaveformHost");
            if (host is null) continue;
            var bars = host.Children.OfType<Rectangle>().ToList();
            for (var i = 0; i < bars.Count && i < scales.Length; i++)
            {
                if (bars[i].RenderTransform is ScaleTransform scale) scale.ScaleY = scales[i];
            }
        }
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
}
