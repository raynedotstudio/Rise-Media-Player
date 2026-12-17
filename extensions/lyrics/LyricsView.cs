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
// State arrives as JSON from the player and seeks are sent back through the seek callback.
internal sealed class LyricsView
{
    private readonly Grid root = new();
    private readonly Action<long> seek;
    private readonly Func<long> position;
    private readonly Action onTick;
    private IReadOnlyList<LyricLineDto> displayLines = Array.Empty<LyricLineDto>();
    private bool isLoading;
    private bool hasMedia;
    private string source = "";
    private string videoId = "";
    private string submitter = "";
    private string submitterKeyId = "";
    private int activeIndex = -1;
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
        Text = ResourceStrings.Get("Lyrics_No_Lyrics_Found") ?? "",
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
    // Rows further than this from the active line are not animated.
    private const int AnimatedWindow = 6;
    private int lastAnimatedIndex = -2;
    private readonly Dictionary<Border, (double Opacity, double Scale, bool Current)> appliedRowState = new(ReferenceEqualityComparer.Instance);
    private bool userScrolling;
    private bool open;
    private FontFamily? lyricFont;
    private double lyricFontSize = LyricsSettings.DefaultFontSize;

    private sealed class WordVisual
    {
        public required LyricWordDto Word { get; init; }
        public required TextBlock Block { get; init; }
        public required CompositeTransform Transform { get; init; }
        public bool IsLit { get; set; }
    }

    private sealed record LyricVisual(LyricLineDto Line, Border RowHost, FrameworkElement Container, ScaleTransform Scale, List<WordVisual> Words);

    // The host receives a standard Grid rather than a custom subclass, so WinUI can resolve its XAML metadata.
    internal Grid Root => root;

    internal LyricsView(Action<long> seek, Func<long> position, Action onTick)
    {
        this.seek = seek;
        this.position = position;
        this.onTick = onTick;
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.Padding = new Thickness(16, 16, 16, 0);

        var content = new Grid { Background = new SolidColorBrush(Colors.Transparent) };
        content.Children.Add(noLyrics);
        content.Children.Add(loading);
        content.Children.Add(scroll);
        scroll.Content = stack;
        Grid.SetRow(content, 1);
        root.Children.Add(content);

        Grid.SetRow(attribution, 2);
        root.Children.Add(attribution);

        scroll.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(OnWheel), true);
        scroll.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnTouch), true);

        highlightTimer = root.DispatcherQueue.CreateTimer();
        highlightTimer.Interval = TimeSpan.FromMilliseconds(60);
        highlightTimer.Tick += (_, _) =>
        {
            onTick();
            UpdateWordHighlights();
        };

        scrollIdleTimer = root.DispatcherQueue.CreateTimer();
        scrollIdleTimer.Interval = TimeSpan.FromMilliseconds(1500);
        scrollIdleTimer.IsRepeating = false;
        scrollIdleTimer.Tick += (_, _) => SetUserScrolling(false);

        root.Unloaded += (_, _) => highlightTimer.Stop();
        Rebuild();
    }

    // Applies a state snapshot from the player. Rebuilds are deferred until the panel is open.
    internal void ApplyState(LyricsStateDto state)
    {
        var incoming = state.DisplayLines ?? Array.Empty<LyricLineDto>();
        var linesChanged = !ReferenceEquals(displayLines, incoming);
        var loadingChanged = isLoading != state.IsLoading;
        displayLines = incoming;
        isLoading = state.IsLoading;
        hasMedia = state.HasMedia;
        source = state.Source ?? "";
        videoId = state.VideoId ?? "";
        submitter = state.Submitter ?? "";
        submitterKeyId = state.SubmitterKeyId ?? "";
        // Rebuilding creates a TextBlock per word, so skip it when neither the lines nor the loading state changed.
        UpdateAttribution();
        if (open && (linesChanged || loadingChanged)) Rebuild();
    }

    // Empty family keeps the app default font. The panel rebuilds only when it is open, as with ApplyState.
    internal void ApplyFont(string family, double size)
    {
        lyricFont = null;
        if (!string.IsNullOrWhiteSpace(family))
        {
            try { lyricFont = new FontFamily(family); }
            catch (Exception) { lyricFont = null; }
        }
        lyricFontSize = size;
        Rebuild();
    }

    // Called when the player reports a new active line, by index into the display lines.
    internal void ApplyActive(int index) => AnimateActive(index);

    // Opens or closes the panel. Highlighting runs only while it is open.
    internal void SetActive(bool active)
    {
        open = active;
        if (active)
        {
            Rebuild();
            highlightTimer.Start();
        }
        else
        {
            highlightTimer.Stop();
        }
    }

    private void UpdateAttribution()
    {
        attribution.Visibility = string.IsNullOrEmpty(source) ? Visibility.Collapsed : Visibility.Visible;
        attribution.Inlines.Clear();
        if (string.IsNullOrEmpty(source)) return;

        if (videoId.Length > 0 && source == LyricsLoader.UnisonSource)
        {
            attribution.Inlines.Add(new Run { Text = ResourceStrings.Get("Lyrics_From_Prefix") });
            attribution.Inlines.Add(CreateLink("Unison", $"https://unison.betterlyrics.org/song/{videoId}"));
            if (submitter.Length > 0)
            {
                attribution.Inlines.Add(new Run { Text = ResourceStrings.Get("Lyrics_Submitted_By_Separator") });
                var curator = submitterKeyId.Length > 0
                    ? $"https://unison.betterlyrics.org/curator/{submitterKeyId}"
                    : $"https://unison.betterlyrics.org/song/{videoId}";
                attribution.Inlines.Add(CreateLink(submitter, curator));
            }
            return;
        }

        attribution.Inlines.Add(new Run { Text = ResourceStrings.Format("Lyrics_Source_Label", source) });
    }

    private static Hyperlink CreateLink(string text, string url)
    {
        var link = new Hyperlink();
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri)) link.NavigateUri = uri;
        link.Inlines.Add(new Run { Text = text });
        return link;
    }

    // Sets the family only when one is chosen. Assigning null to FontFamily throws in WinUI.
    private void ApplyLyricFont(TextBlock block)
    {
        if (lyricFont != null) block.FontFamily = lyricFont;
    }

    private void Rebuild()
    {
        stack.Children.Clear();
        visuals.Clear();
        appliedRowState.Clear();
        lastAnimatedIndex = -2;
        var hasLines = displayLines.Count > 0;
        loading.Visibility = isLoading ? Visibility.Visible : Visibility.Collapsed;
        noLyrics.Visibility = !hasLines && !isLoading ? Visibility.Visible : Visibility.Collapsed;
        scroll.Visibility = hasLines ? Visibility.Visible : Visibility.Collapsed;

        var hoverBg = ResourceBrush("SubtleFillColorSecondaryBrush");
        var pressedBg = ResourceBrush("SubtleFillColorTertiaryBrush");
        foreach (var line in displayLines)
        {
            if (line is null) continue;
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
                foreach (var word in line.Words ?? Array.Empty<LyricWordDto>())
                {
                    if (word is null) continue;
                    var wordText = word.Text ?? "";
                    var hasTrailingSpace = wordText.Length > 0 && char.IsWhiteSpace(wordText[^1]);
                    var display = wordText.TrimEnd();
                    if (display.Length == 0) continue;
                    var transform = new CompositeTransform { ScaleX = 0.95, ScaleY = 0.95, TranslateY = 0 };
                    var tb = new TextBlock
                    {
                        Text = display,
                        FontSize = lyricFontSize,
                        FontWeight = FontWeights.Bold,
                        Opacity = 0.38,
                        Margin = hasTrailingSpace ? new Thickness(0, 0, 7, 0) : new Thickness(0),
                        RenderTransformOrigin = new Point(0.5, 0.7),
                        RenderTransform = transform
                    };
                    ApplyLyricFont(tb);
                    wrap.Children.Add(tb);
                    words.Add(new WordVisual { Word = word, Block = tb, Transform = transform });
                }
                container = wrap;
            }
            else
            {
                var plain = new TextBlock
                {
                    Text = line.Text ?? "",
                    FontSize = isCredits ? 16 : lyricFontSize,
                    FontWeight = FontWeights.Bold,
                    TextWrapping = TextWrapping.Wrap,
                    Opacity = isCredits ? 0.7 : 1,
                    RenderTransformOrigin = new Point(0, 0.5),
                    RenderTransform = scale
                };
                ApplyLyricFont(plain);
                container = plain;
            }

            var normalBg = new SolidColorBrush(Colors.Transparent);
            var rowHost = new Border
            {
                Padding = new Thickness(10, 3, 10, 3),
                Margin = new Thickness(0),
                CornerRadius = new CornerRadius(4),
                Background = normalBg,
                Child = container
            };
            if (hoverBg is not null)
            {
                rowHost.PointerEntered += (_, _) => rowHost.Background = hoverBg;
                rowHost.PointerReleased += (_, _) => rowHost.Background = hoverBg;
            }
            rowHost.PointerExited += (_, _) => rowHost.Background = normalBg;
            if (pressedBg is not null) rowHost.PointerPressed += (_, _) => rowHost.Background = pressedBg;
            if (line.HasTimestamp)
                rowHost.Tapped += (_, _) => seek(line.TimeMs);

            stack.Children.Add(rowHost);
            visuals.Add(new LyricVisual(line, rowHost, container, scale, words));
        }

        AnimateActive(activeIndex);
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
        lastAnimatedIndex = -2;
        AnimateActive(activeIndex);
    }

    private static Brush? ResourceBrush(string key)
    {
        try { return Application.Current.Resources.TryGetValue(key, out var value) ? value as Brush : null; }
        catch (Exception) { return null; }
    }

    private static Brush AccentBrush() => ResourceBrush("AccentTextFillColorPrimaryBrush")
        ?? new SolidColorBrush(Colors.DodgerBlue);

    private void AnimateActive(int active)
    {
        activeIndex = active;
        if (lastAnimatedIndex == active && active >= 0) return;
        lastAnimatedIndex = active;
        if (visuals.Count == 0) return;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(280));
        var storyboard = new Storyboard();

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
            var state = (targetOpacity, targetScale, isCurrent);
            if (appliedRowState.TryGetValue(rowHost, out var previous) && previous == state) continue;
            appliedRowState[rowHost] = state;

            // Theme brushes can be missing in an extension context; never assign null to Foreground.
            var textBrush = isCurrent ? AccentBrush() : ResourceBrush("TextFillColorPrimaryBrush");
            if (textBrush is not null)
            {
                if (container is TextBlock single) single.Foreground = textBrush;
                foreach (var w in words) w.Block.Foreground = textBrush;
            }

            // Only rows near the active line animate; distant rows snap to their resting state to keep each change cheap.
            if (distance > AnimatedWindow)
            {
                container.Opacity = targetOpacity;
                scale.ScaleX = targetScale;
                scale.ScaleY = targetScale;
                continue;
            }

            AddAnimation(storyboard, container, "Opacity", targetOpacity, duration, ease);
            AddAnimation(storyboard, scale, "ScaleX", targetScale, duration, ease);
            AddAnimation(storyboard, scale, "ScaleY", targetScale, duration, ease);

            if (!isCurrent && words.Count > 0)
            {
                foreach (var w in words)
                {
                    if (!w.IsLit) continue;
                    w.IsLit = false;
                    AddWordAnimations(storyboard, w, lit: false);
                }
            }
        }

        if (storyboard.Children.Count > 0) storyboard.Begin();

        if (activeHost != null && open && !userScrolling)
        {
            // Scroll after the current layout pass; changing the offset mid-layout re-enters layout and can cycle.
            root.DispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    var pt = activeHost.TransformToVisual(stack).TransformPoint(new Point(0, 0));
                    var topOffset = Math.Max(0, pt.Y - 4);
                    if (Math.Abs(topOffset - scroll.VerticalOffset) < 1) return;
                    scroll.ChangeView(null, topOffset, null, disableAnimation: false);
                }
                catch { }
            });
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
        if (!hasMedia) return;
        if (activeIndex < 0 || activeIndex >= visuals.Count) return;
        var visual = visuals[activeIndex];
        if (!visual.Line.HasWordTiming) return;

        var pos = position();
        var storyboard = new Storyboard();
        foreach (var w in visual.Words)
        {
            var shouldLight = w.Word.TimeMs <= pos + 80;
            if (shouldLight == w.IsLit) continue;
            w.IsLit = shouldLight;
            AddWordAnimations(storyboard, w, shouldLight);
        }
        if (storyboard.Children.Count > 0) storyboard.Begin();
    }

    private static void AddWordAnimations(Storyboard storyboard, WordVisual word, bool lit)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(160));
        AddAnimation(storyboard, word.Block, "Opacity", lit ? 1.0 : 0.35, duration, ease);
        AddAnimation(storyboard, word.Transform, "ScaleX", lit ? 1.05 : 0.94, duration, ease);
        AddAnimation(storyboard, word.Transform, "ScaleY", lit ? 1.05 : 0.94, duration, ease);
        AddAnimation(storyboard, word.Transform, "TranslateY", lit ? -2.5 : 0.0, duration, ease);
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
            // Never report more width than the parent offered, otherwise the parent re-measures and the layout can cycle.
            var width = double.IsInfinity(availableSize.Width) ? maxWidth : Math.Min(maxWidth, availableSize.Width);
            return new Size(width, y + rowHeight);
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
