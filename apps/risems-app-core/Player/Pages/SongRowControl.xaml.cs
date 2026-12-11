using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Rise.App.Player;

// Song row ported from Screenbox's MediaListViewItem. Detail columns appear at the
// breakpoints used by Screenbox's AdaptiveLayoutBreakpointsBehavior (390, 580, 740).
public sealed partial class SongRowControl : UserControl
{
    private static readonly double[] Breakpoints = [390, 580, 740];

    private LibraryHubEntry? entry;
    private int level = -1;

    public SongRowControl()
    {
        InitializeComponent();
        SizeChanged += OnSizeChanged;
        PointerPressed += OnRowPointerPressed;
        PointerReleased += OnRowPointerReleased;
        PointerCanceled += OnRowPointerReleased;
        PointerExited += OnRowPointerReleased;
        PointerEntered += OnRowPointerEntered;
        PointerExited += OnRowPointerExited;
    }

    public LibraryHubEntry? Entry
    {
        get => entry;
        set
        {
            entry = value;
            UpdateText();
        }
    }

    // Text colour for the row. Defaults to the theme colour; artist pages pass their Apple-derived colour.
    public static readonly DependencyProperty TextBrushProperty = DependencyProperty.Register(
        nameof(TextBrush), typeof(Brush), typeof(SongRowControl), new PropertyMetadata(null, OnTextBrushChanged));

    public Brush? TextBrush
    {
        get => (Brush?)GetValue(TextBrushProperty);
        set => SetValue(TextBrushProperty, value);
    }

    private static void OnTextBrushChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not SongRowControl row || e.NewValue is not Brush brush) return;
        row.TitleText.Foreground = brush;
        row.TrackNumberText.Foreground = brush;
        row.DurationText.Foreground = brush;
        row.GenreText.Foreground = brush;
        row.ArtistText.Foreground = brush;
        row.AlbumText.Foreground = brush;
    }

    private void UpdateText()
    {
        if (entry is null) return;
        TrackNumberText.Text = entry.TrackNumberText;
        TitleText.Text = entry.Title;
        ArtistText.Text = entry.Artist;
        AlbumText.Text = entry.Album;
        GenreText.Text = entry.Genre;
        DurationText.Text = entry.LengthText;
    }

    // Screenbox nudges the row on press through RootGridTranslateTransform.
    private void OnRowPointerPressed(object sender, PointerRoutedEventArgs e) => RootGridTranslateTransform.Y = 1;

    private void OnRowPointerReleased(object sender, PointerRoutedEventArgs e) => RootGridTranslateTransform.Y = 0;

    // The play glyph replaces the track number on hover, as in Screenbox's indicator column.
    private void OnRowPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        PlayIndicatorIcon.Visibility = Visibility.Visible;
        TrackNumberText.Visibility = Visibility.Collapsed;
    }

    private void OnRowPointerExited(object sender, PointerRoutedEventArgs e)
    {
        PlayIndicatorIcon.Visibility = Visibility.Collapsed;
        TrackNumberText.Visibility = Visibility.Visible;
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        int target = 0;
        foreach (double breakpoint in Breakpoints)
        {
            if (e.NewSize.Width >= breakpoint) target++;
        }
        if (target == level) return;
        level = target;
        ApplyLevel(target);
    }

    private void ApplyLevel(int target)
    {
        ArtistColumn.Width = target >= 1 ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        AlbumColumn.Width = target >= 2 ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        GenreColumn.Width = target >= 3 ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        ArtistButton.Visibility = target >= 1 ? Visibility.Visible : Visibility.Collapsed;
        AlbumButton.Visibility = target >= 2 ? Visibility.Visible : Visibility.Collapsed;
        GenreText.Visibility = target >= 3 ? Visibility.Visible : Visibility.Collapsed;
    }
}