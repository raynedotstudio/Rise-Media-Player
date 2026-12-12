using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using System;
using Rise.App.Player.Services;

namespace Rise.App.Player;

// Animates the docked sidebar column width and its top offset under the title bar.
internal sealed class SidebarColumnController
{
    private const double DefaultWidth = 360;
    private const double MinWidth = 280;
    private const double MinVideoWidth = 420;
    private const double MaxWidth = 720;
    private const double DurationMs = 160;

    private readonly ColumnDefinition column;
    private readonly FrameworkElement host;
    private readonly TranslateTransform transform;
    private readonly FrameworkElement splitter;
    private readonly FrameworkElement windowLayout;
    private readonly FrameworkElement widthFallback;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer widthTimer;
    private double width;
    private Storyboard? chromeStoryboard;
    private double animateFrom;
    private double animateTarget;
    private bool animateOpen;
    private DateTime animateStarted;

    public SidebarColumnController(
        ColumnDefinition column,
        FrameworkElement host,
        TranslateTransform transform,
        FrameworkElement splitter,
        FrameworkElement windowLayout,
        FrameworkElement widthFallback,
        Microsoft.UI.Dispatching.DispatcherQueueTimer timer)
    {
        this.column = column;
        this.host = host;
        this.transform = transform;
        this.splitter = splitter;
        this.windowLayout = windowLayout;
        this.widthFallback = widthFallback;
        widthTimer = timer;
        width = PlayerSettingsStore.Instance.LoadSidebarWidth(DefaultWidth);
        widthTimer.Interval = TimeSpan.FromMilliseconds(16);
        widthTimer.Tick += OnWidthTick;
    }

    // The window bounds the sidebar so the video keeps a usable minimum width.
    public double Clamp(double requested)
    {
        var windowWidth = windowLayout.ActualWidth > 0 ? windowLayout.ActualWidth : widthFallback.ActualWidth;
        var max = Math.Max(MinWidth, Math.Min(MaxWidth, windowWidth - MinVideoWidth));
        return Math.Clamp(requested, MinWidth, max);
    }

    public void Open() => Animate(open: true);

    public void Close() => Animate(open: false);

    public void RememberWidth()
    {
        if (column.Width.Value <= MinWidth) return;
        width = Clamp(column.Width.Value);
        PlayerSettingsStore.Instance.SaveSidebarWidth(width);
    }

    // GridLength is not storyboard-animatable, so the column width is stepped per tick on the UI thread.
    private void Animate(bool open)
    {
        if (!open) RememberWidth();
        var target = open ? Clamp(width) : 0;
        if (open) width = target;
        splitter.Visibility = (open && IsTouchPresent()).ToVisibility();

        // Auto/Star columns report a negative Width.Value, so the starting width is clamped to zero.
        var from = Math.Max(0, column.ActualWidth > 0 ? column.ActualWidth : column.Width.Value);
        widthTimer.Stop();
        if (Math.Abs(from - target) < 0.5)
        {
            column.Width = new GridLength(target);
            if (!open) Finished?.Invoke();
            return;
        }

        animateFrom = from;
        animateTarget = target;
        animateOpen = open;
        animateStarted = DateTime.UtcNow;
        widthTimer.Start();
    }

    private void OnWidthTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        var t = Math.Clamp((DateTime.UtcNow - animateStarted).TotalMilliseconds / DurationMs, 0, 1);
        var eased = t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
        column.Width = new GridLength(Math.Max(0, animateFrom + (animateTarget - animateFrom) * eased));
        if (t < 1) return;
        widthTimer.Stop();
        if (!animateOpen) Finished?.Invoke();
    }

    // Raised when a close animation completes, so the page can collapse the panels it no longer shows.
    public event Action? Finished;

    // The title bar hides on idle, so the docked panel only follows its top offset.
    public void UpdateChrome(Thickness target)
    {
        if (host.Visibility != Visibility.Visible) return;
        if (host.Margin == target) return;

        chromeStoryboard?.Stop();
        var storyboard = new Storyboard();

        // The top offset is animated through the transform so the row layout does not reflow each frame.
        var fromOffset = host.Margin.Top - target.Top;
        host.Margin = target;
        transform.Y = fromOffset;
        var offset = new DoubleAnimation
        {
            From = fromOffset, To = 0, Duration = TimeSpan.FromMilliseconds(160),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        Storyboard.SetTarget(offset, transform);
        Storyboard.SetTargetProperty(offset, "Y");
        storyboard.Children.Add(offset);

        chromeStoryboard = storyboard;
        storyboard.Begin();
    }

    // Touch decides whether the grabber is shown, so mouse-only users never see it.
    private static bool IsTouchPresent()
    {
        try { return new Windows.Devices.Input.TouchCapabilities().TouchPresent > 0; }
        catch { return false; }
    }
}
