using System;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace RiseMS.Flyouts;

// Now-playing card: app identity, artwork, title/artist, transport buttons, and progress.
internal sealed class MediaCard
{
    private readonly MediaService media;
    private readonly Border card;
    private readonly Image thumbnail;
    private readonly TextBlock title;
    private readonly TextBlock artist;
    private readonly TextBlock elapsed;
    private readonly TextBlock remaining;
    private readonly Slider progress;
    private readonly Button playButton;
    private readonly FontIcon playIcon;
    private readonly DispatcherTimer tick;

    public event Action? PlayRequested;
    public event Action? PreviousRequested;
    public event Action? NextRequested;

    public MediaCard(MediaService media)
    {
        this.media = media;
        card = new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
            Padding = new Thickness(16),
        };

        thumbnail = new Image { Width = 88, Height = 88, Stretch = Microsoft.UI.Xaml.Media.Stretch.UniformToFill };
        title = new TextBlock { FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        artist = new TextBlock { FontSize = 13, Opacity = 0.8, TextTrimming = TextTrimming.CharacterEllipsis };

        var appIcon = new Image { Width = 16, Height = 16 };
        try
        {
            appIcon.Source = new BitmapImage(new Uri("ms-appx:///Assets/App/Square44x44Logo.targetsize-24.png"));
        }
        catch (Exception)
        {
            // Icon is cosmetic; the card still works without it.
        }
        var appName = new TextBlock { Text = "Rise Media Player", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        var appRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        appRow.Children.Add(appIcon);
        appRow.Children.Add(appName);

        var textStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        textStack.Children.Add(title);
        textStack.Children.Add(artist);

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var headerLeft = new StackPanel { Spacing = 12 };
        headerLeft.Children.Add(appRow);
        headerLeft.Children.Add(textStack);
        Grid.SetColumn(thumbnail, 1);
        header.Children.Add(headerLeft);
        header.Children.Add(thumbnail);

        var previous = TransportButton("\uE892", () => PreviousRequested?.Invoke());
        playIcon = new FontIcon { Glyph = "\uE768", FontSize = 16 };
        playButton = new Button { Content = playIcon, Style = null, Width = 44, Height = 36, Padding = new Thickness(0) };
        playButton.Click += (_, _) => PlayRequested?.Invoke();
        var next = TransportButton("\uE893", () => NextRequested?.Invoke());

        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, HorizontalAlignment = HorizontalAlignment.Center };
        controls.Children.Add(previous);
        controls.Children.Add(playButton);
        controls.Children.Add(next);

        elapsed = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        remaining = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        progress = new Slider { Minimum = 0, Maximum = 1, IsEnabled = false, VerticalAlignment = VerticalAlignment.Center };
        var progressRow = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        progressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        progressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        progressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(elapsed, 0);
        Grid.SetColumn(progress, 1);
        Grid.SetColumn(remaining, 2);
        progressRow.Children.Add(elapsed);
        progressRow.Children.Add(progress);
        progressRow.Children.Add(remaining);

        var stack = new StackPanel { Spacing = 10 };
        stack.Children.Add(header);
        stack.Children.Add(controls);
        stack.Children.Add(progressRow);
        card.Child = stack;

        tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        tick.Tick += (_, _) => Refresh();
        card.Loaded += (_, _) => tick.Start();
        card.Unloaded += (_, _) => tick.Stop();
    }

    // The element to place in the flyout layout.
    public Border Root => card;

    public Visibility Visibility
    {
        get => card.Visibility;
        set => card.Visibility = value;
    }

    // Pushes the latest SMTC state into the card's controls.
    public void Refresh()
    {
        title.Text = string.IsNullOrEmpty(media.Title) ? "Nothing playing" : media.Title;
        artist.Text = media.Artist;
        playIcon.Glyph = media.IsPlaying ? "\uE769" : "\uE768";

        var duration = media.Duration.TotalSeconds;
        var position = Math.Clamp(media.Position.TotalSeconds, 0, Math.Max(duration, 0));
        progress.Maximum = Math.Max(duration, 1);
        progress.Value = position;
        elapsed.Text = Format(media.Position);
        remaining.Text = Format(media.Duration);

        if (media.Thumbnail is IRandomAccessStreamReference reference)
        {
            _ = LoadThumbnailAsync(reference);
        }
        else
        {
            thumbnail.Source = null;
        }
    }

    private async System.Threading.Tasks.Task LoadThumbnailAsync(IRandomAccessStreamReference reference)
    {
        try
        {
            using var stream = await reference.OpenReadAsync();
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            thumbnail.Source = bitmap;
        }
        catch (Exception)
        {
            thumbnail.Source = null;
        }
    }

    private static Button TransportButton(string glyph, Action onClick)
    {
        var button = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = 14 },
            Width = 40,
            Height = 36,
            Padding = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
        };
        button.Click += (_, _) => onClick();
        return button;
    }

    private static string Format(TimeSpan time) => time.TotalHours >= 1
        ? time.ToString(@"h\:mm\:ss")
        : time.ToString(@"m\:ss");
}
