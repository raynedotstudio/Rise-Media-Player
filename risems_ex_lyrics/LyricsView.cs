using System;
using System.Collections.Generic;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Dispatching;
using Windows.Foundation;

namespace Rise.Lyrics;

// Renders the synced lyrics panel. Built in code so the extension does not need XAML compilation.
public sealed class LyricsView : Grid, ILyricsActivation
{
    private readonly ILyricsHost host;
    private readonly StackPanel stack = new() { Spacing = 2, Padding = new Thickness(0, 4, 0, 16) };
    private readonly ScrollViewer scroll = new()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
        VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
    };
    private readonly TextBlock noLyrics = new()
    {
        Text = "No lyrics found.",
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center,
        TextAlignment = TextAlignment.Center,
        Margin = new Thickness(12),
    };
    private readonly ProgressRing loading = new()
    {
        IsActive = true,
        Width = 32,
        Height = 32,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Visibility = Visibility.Collapsed,
    };
    private readonly TextBlock attribution = new()
    {
        Margin = new Thickness(0, 0, 0, 12),
        TextWrapping = TextWrapping.Wrap,
        Visibility = Visibility.Collapsed,
    };
    private readonly DispatcherQueueTimer highlightTimer;
    private readonly DispatcherQueueTimer scrollIdleTimer;
    private readonly List<LyricVisual> visuals = new();
    private LyricLine? lastAnimated;
    private bool userScrolling;
    private bool open;
    private bool dirty = true;

    private sealed class WordVisual
    {
        public required LyricWord Word { get; init; }
        public required TextBlock Block { get; init; }
        public required CompositeTransform Transform { get; init; }
        public bool IsLit { get; set; }
    }

    private sealed record LyricVisual(LyricLine Line, Border RowHost, FrameworkElement Container, ScaleTransform Scale, List<WordVisual> Words);

    public LyricsView(ILyricsHost host)
    {
        this.host = host;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Padding = new Thickness(16, 16, 16, 0);

        var content = new Grid { Background = new SolidColorBrush(Colors.Transparent) };
        content.Children.Add(noLyrics);
        content.Children.Add(loading);
        content.Children.Add(scroll);
        scroll.Content = stack;
        SetRow(content, 1);
        Children.Add(content);

        SetRow(attribution, 2);
        Children.Add(attribution);

        scroll.AddHandler(PointerWheelChangedEvent, new PointerEventHandler(OnWheel), true);
        scroll.AddHandler(PointerPressedEvent, new PointerEventHandler(OnTouch), true);

        highlightTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        highlightTimer.Interval = TimeSpan.FromMilliseconds(60);
        highlightTimer.Tick += (_, _) => UpdateWordHighlights();

        scrollIdleTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        scrollIdleTimer.Interval = TimeSpan.FromMilliseconds(1500);
        scrollIdleTimer.IsRepeating = false;
        scrollIdleTimer.Tick += (_, _) => SetUserScrolling(false);

        host.Changed += (_, _) => OnHostChanged();
        host.ActiveLineChanged += (_, line) => OnActiveLineChanged(line);
        Unloaded += (_, _) => highlightTimer.Stop();
        Rebuild();
    }

    // The host calls this when the panel opens or closes. Rebuilds are deferred until the panel is open.
    public void SetActive(bool active)
    {
        open = active;
        if (active)
        {
            Rebuild();
            highlightTimer.Start();
            AnimateActive(host.ActiveLine);
        }
        else
        {
            highlightTimer.Stop();
        }
    }

    private void OnHostChanged()
    {
        if (open) Rebuild();
        else dirty = true;
    }

    private void UpdateAttribution()
    {
        var source = host.Source;
        attribution.Visibility = string.IsNullOrEmpty(source) ? Visibility.Collapsed : Visibility.Visible;
        attribution.Inlines.Clear();
        if (string.IsNullOrEmpty(source)) return;

        if (host.VideoId.Length > 0 && source == "Lyrics from Unison")
        {
            attribution.Inlines.Add(new Run { Text = "Lyrics from " });
            attribution.Inlines.Add(CreateLink("Unison", $"https://unison.betterlyrics.org/song/{host.VideoId}"));
            if (host.Submitter.Length > 0)
            {
                attribution.Inlines.Add(new Run { Text = " \u00B7 submitted by " });
                var curator = host.SubmitterKeyId.Length > 0
                    ? $"https://unison.betterlyrics.org/curator/{host.SubmitterKeyId}"
                    : $"https://unison.betterlyrics.org/song/{host.VideoId}";
                attribution.Inlines.Add(CreateLink(host.Submitter, curator));
            }
            return;
        }

        attribution.Inlines.Add(new Run { Text = source });
    }

    private static Hyperlink CreateLink(string text, string url)
    {
        var link = new Hyperlink { NavigateUri = new Uri(url) };
        link.Inlines.Add(new Run { Text = text });
        return link;
    }

    private void Rebuild()
    {
        dirty = false;
        stack.Children.Clear();
        visuals.Clear();
        lastAnimated = null;
        var hasLines = host.DisplayLines.Count > 0;
        loading.Visibility = host.IsLoading ? Visibility.Visible : Visibility.Collapsed;
        noLyrics.Visibility = !hasLines && !host.IsLoading ? Visibility.Visible : Visibility.Collapsed;
        scroll.Visibility = hasLines ? Visibility.Visible : Visibility.Collapsed;

        foreach (var line in host.DisplayLines)
        {
            var scale = new ScaleTransform { ScaleX = 0.86, ScaleY = 0.86 };
            var isCredits = !line.HasTimestamp;
            FrameworkElement container;
            var words = new List<WordVisual>();

            if (line.HasWordTiming)
            {
                var wrap = new WordWrapPanel
                {
                    RenderTransformOrigin = new Point(0, 0.5),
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
                        FontWeight = FontWeights.Bold,
                        Opacity = 0.38,
                        Margin = hasTrailingSpace ? new Thickness(0, 0, 7, 0) : new Thickness(0),
                        RenderTransformOrigin = new Point(0.5, 0.7),
                        RenderTransform = transform
                    };
                    wrap.Children.Add(tb);
                    words.Add(new WordVisual { Word = word, Block = tb, Transform = transform });
                }
                container = wrap;
            }
            else
            {
                container = new TextBlock
                {
                    Text = line.Text,
                    FontSize = isCredits ? 16 : 24,
                    FontWeight = FontWeights.Bold,
                    TextWrapping = TextWrapping.Wrap,
                    Opacity = isCredits ? 0.7 : 1,
                    RenderTransformOrigin = new Point(0, 0.5),
                    RenderTransform = scale
                };
            }

            var hoverBg = Application.Current.Resources["SubtleFillColorSecondaryBrush"] as Brush;
            var pressedBg = Application.Current.Resources["SubtleFillColorTertiaryBrush"] as Brush;
            var normalBg = new SolidColorBrush(Colors.Transparent);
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
                rowHost.Tapped += (_, _) => host.Seek(line.TimeMs);

            stack.Children.Add(rowHost);
            visuals.Add(new LyricVisual(line, rowHost, container, scale, words));
        }

        UpdateAttribution();
        AnimateActive(host.ActiveLine);
    }

    // Only real user input marks scrolling; programmatic ChangeView calls for the active line must not.
    private void OnWheel(object sender, PointerRoutedEventArgs e) => MarkUserScrolling();

    private void OnTouch(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Mouse) MarkUserScrolling();
    }

    private void MarkUserScrolling()
    {
        SetUserScrolling(true);
        scrollIdleTimer.Stop();
        scrollIdleTimer.Start();
    }

    private void SetUserScrolling(bool scrolling)
    {
        if (userScrolling == scrolling) return;
        userScrolling = scrolling;
        lastAnimated = null;
        AnimateActive(host.ActiveLine);
    }

    // Called by the host when the active line changes.
    public void OnActiveLineChanged(LyricLine? line) => AnimateActive(line);

    private void AnimateActive(LyricLine? active)
    {
        if (ReferenceEquals(lastAnimated, active) && active != null) return;
        lastAnimated = active;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(280));
        var storyboard = new Storyboard();

        var activeIndex = -1;
        for (var i = 0; i < visuals.Count; i++)
            if (ReferenceEquals(visuals[i].Line, active)) { activeIndex = i; break; }

        Border? activeHost = null;
        for (var index = 0; index < visuals.Count; index++)
        {
            var (line, rowHost, container, scale, words) = visuals[index];
            var isCurrent = index == activeIndex;
            if (isCurrent) activeHost = rowHost;

            rowHost.Margin = isCurrent ? new Thickness(0, 8, 0, 8) : new Thickness(0);

            // Opacity falls off with distance from the active line, with a floor.
            var distance = activeIndex < 0 ? 0 : Math.Abs(index - activeIndex);
            var targetOpacity = isCurrent ? 1.0 : Math.Max(0.05, 0.8 - 0.12 * (distance - 1));
            if (userScrolling) targetOpacity = 1.0;
            var targetScale = isCurrent ? 1.0 : 0.86;
            var textBrush = (Brush)Application.Current.Resources[isCurrent ? "AccentTextFillColorPrimaryBrush" : "TextFillColorPrimaryBrush"];
            if (container is TextBlock single) single.Foreground = textBrush;
            foreach (var w in words) w.Block.Foreground = textBrush;

            AddAnimation(storyboard, container, "Opacity", targetOpacity, duration, ease);
            AddAnimation(storyboard, scale, "ScaleX", targetScale, duration, ease);
            AddAnimation(storyboard, scale, "ScaleY", targetScale, duration, ease);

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

        if (activeHost != null && open && !userScrolling)
        {
            try
            {
                var pt = activeHost.TransformToVisual(stack).TransformPoint(new Point(0, 0));
                var topOffset = Math.Max(0, pt.Y - 4);
                scroll.ChangeView(null, topOffset, null, disableAnimation: false);
            }
            catch { }
        }
    }

    private static void AddAnimation(Storyboard storyboard, DependencyObject target, string property, double to, Duration duration, EasingFunctionBase ease)
    {
        var anim = new DoubleAnimation { To = to, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(anim, target);
        Storyboard.SetTargetProperty(anim, property);
        storyboard.Children.Add(anim);
    }

    private void UpdateWordHighlights()
    {
        if (!host.HasMedia) return;
        host.SyncPosition();
        var active = host.ActiveLine;
        if (active == null || !active.HasWordTiming) return;

        var pos = host.PositionMs;
        foreach (var visual in visuals)
        {
            if (!ReferenceEquals(visual.Line, active)) continue;
            foreach (var w in visual.Words)
            {
                var shouldLight = w.Word.TimeMs <= pos + 80;
                if (shouldLight == w.IsLit) continue;
                w.IsLit = shouldLight;
                AnimateWord(w, shouldLight);
            }
            break;
        }
    }

    private static void AnimateWord(WordVisual word, bool lit)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(160));
        var storyboard = new Storyboard();
        AddAnimation(storyboard, word.Block, "Opacity", lit ? 1.0 : 0.35, duration, ease);
        AddAnimation(storyboard, word.Transform, "ScaleX", lit ? 1.05 : 0.94, duration, ease);
        AddAnimation(storyboard, word.Transform, "ScaleY", lit ? 1.05 : 0.94, duration, ease);
        AddAnimation(storyboard, word.Transform, "TranslateY", lit ? -2.5 : 0.0, duration, ease);
        storyboard.Begin();
    }

    private sealed class WordWrapPanel : Panel
    {
        protected override Size MeasureOverride(Size availableSize)
        {
            double x = 0, y = 0, rowHeight = 0, maxWidth = 0;
            var limit = double.IsInfinity(availableSize.Width) ? double.MaxValue : availableSize.Width;
            foreach (var child in Children)
            {
                child.Measure(new Size(limit, availableSize.Height));
                var sz = child.DesiredSize;
                if (x > 0 && x + sz.Width > limit)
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
            return new Size(maxWidth, y + rowHeight);
        }

        protected override Size ArrangeOverride(Size finalSize)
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
                child.Arrange(new Rect(x, y, sz.Width, sz.Height));
                x += sz.Width;
                rowHeight = Math.Max(rowHeight, sz.Height);
            }
            return finalSize;
        }
    }
}
