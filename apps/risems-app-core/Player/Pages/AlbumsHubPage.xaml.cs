using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Rise.Library;

namespace Rise.App.Player;

public sealed partial class AlbumsHubPage : Page
{
    private readonly PlayerViewModel viewModel;
    private readonly Random random = new();
    private string sortKey = "title";
    private string? genreFilter;
    private IReadOnlyList<AlbumsHubItem> contextAlbumItems = Array.Empty<AlbumsHubItem>();

    public AlbumsHubPage(PlayerViewModel viewModel)
    {
        this.viewModel = viewModel;
        InitializeComponent();
        Loaded += async (_, _) => await RefreshAsync();
    }

    public ObservableCollection<AlbumGroup> Groups { get; } = new();

    public bool IsLoading { get; private set; }

    private async Task RefreshAsync()
    {
        IsLoading = true;
        try
        {
            await viewModel.RefreshLibraryIndexAsync();
            Rebuild();
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void Rebuild()
    {
        var audio = viewModel.LibraryIndexer.Items
            .Where(i => MediaFormats.AudioExtensions.Contains(i.Extension, StringComparer.OrdinalIgnoreCase))
            .Select(i => new AlbumsHubItem(i))
            .ToList();

        RebuildGenreMenu(audio);
        if (genreFilter is { } genre)
            audio = audio.Where(i => i.Genre == genre).ToList();

        IEnumerable<IGrouping<string, AlbumsHubItem>> grouped = sortKey switch
        {
            "artist" => audio.OrderBy(i => i.Artist, StringComparer.CurrentCultureIgnoreCase).GroupBy(i => LetterOf(i.Artist)),
            "year" => audio.OrderByDescending(i => i.Year).GroupBy(i => i.Year == 0 ? "#" : i.Year.ToString()),
            "date" => audio.OrderByDescending(i => i.Modified).GroupBy(i => i.Modified.ToString("yyyy")),
            _ => audio.OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).GroupBy(i => LetterOf(i.Title)),
        };

        Groups.Clear();
        foreach (var group in grouped)
            Groups.Add(new AlbumGroup(group.Key, group.ToList()));

        SortByText.Text = sortKey switch
        {
            "artist" => "Artist",
            "year" => "Year",
            "date" => "Date added",
            _ => "Title",
        };
    }

    // Null means all genres. The empty string is the "unknown genre" option.
    private void RebuildGenreMenu(IReadOnlyList<AlbumsHubItem> audio)
    {
        var genres = audio.Select(i => i.Genre ?? string.Empty).Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(g => g.Length == 0 ? 1 : 0).ThenBy(g => g, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        GenreFlyout.Items.Clear();
        GenreFlyout.Items.Add(CreateGenreItem("All genres", null));
        foreach (var genre in genres)
            GenreFlyout.Items.Add(CreateGenreItem(genre.Length == 0 ? "Unknown genre" : genre, genre));

        GenreText.Text = genreFilter is null ? "All genres" : genreFilter.Length == 0 ? "Unknown genre" : genreFilter;
    }

    private RadioMenuFlyoutItem CreateGenreItem(string text, string? genre)
    {
        var item = new RadioMenuFlyoutItem { Text = text, GroupName = "Genre", Tag = genre, IsChecked = genre == genreFilter };
        item.Click += OnGenreClick;
        return item;
    }

    private void OnGenreClick(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioMenuFlyoutItem item) return;
        genreFilter = item.Tag as string;
        Rebuild();
    }

    private static string LetterOf(string? value)
    {
        var first = string.IsNullOrWhiteSpace(value) ? '#' : char.ToUpperInvariant(value.Trim()[0]);
        return char.IsLetter(first) ? first.ToString() : "#";
    }

    private void OnSortClick(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioMenuFlyoutItem { Tag: string tag }) return;
        sortKey = tag;
        Rebuild();
    }

    private void OnGroupLetterClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key }) return;
        var target = Groups.FirstOrDefault(g => g.Key == key);
        if (target?.Items.FirstOrDefault() is { } first)
            AlbumGridView.ScrollIntoView(first, ScrollIntoViewAlignment.Leading);
    }

    private async void OnAlbumCardLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: AlbumsHubItem item })
            await item.LoadArtAsync();
    }

    private void OnAlbumRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: AlbumsHubItem item } element) return;
        contextAlbumItems = Groups.SelectMany(g => g.Items)
            .Where(i => i.Album == item.Album && i.Artist == item.Artist)
            .ToList();
        FlyoutBase.ShowAttachedFlyout(element);
        e.Handled = true;
    }

    private async void OnAlbumClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is AlbumsHubItem item)
            await viewModel.OpenAsync(new[] { item.Path }, scanFolder: false);
    }

    private async void OnShuffleClick(object sender, RoutedEventArgs e)
    {
        var paths = Groups.SelectMany(g => g.Items).Select(i => i.Path).ToList();
        if (paths.Count == 0) return;

        for (var i = paths.Count - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (paths[i], paths[j]) = (paths[j], paths[i]);
        }

        await viewModel.OpenAsync(paths, scanFolder: false);
    }

    private void OnContextPlayNextClick(object sender, RoutedEventArgs e) => EnqueueSelected(playNext: true);

    private void OnContextAddClick(object sender, RoutedEventArgs e) => EnqueueSelected(playNext: false);

    private void EnqueueSelected(bool playNext)
    {
        if (contextAlbumItems.Count == 0) return;
        viewModel.EnqueuePaths(contextAlbumItems.Select(i => i.Path).ToList(), playNext);
    }

    private async void OnContextPlayClick(object sender, RoutedEventArgs e)
    {
        if (contextAlbumItems.Count == 0) return;
        await viewModel.OpenAsync(contextAlbumItems.Select(i => i.Path).ToList(), scanFolder: false);
    }

    private void OnContextShowAlbumClick(object sender, RoutedEventArgs e) => AlbumGridView.ScrollIntoView(contextAlbumItems.FirstOrDefault());

    private void OnContextShowArtistClick(object sender, RoutedEventArgs e) { }
}

public sealed class AlbumGroup
{
    public AlbumGroup(string key, IReadOnlyList<AlbumsHubItem> items)
    {
        Key = key;
        Items = new ObservableCollection<AlbumsHubItem>(items);
    }

    public string Key { get; }

    public ObservableCollection<AlbumsHubItem> Items { get; }
}

public sealed class AlbumsHubItem : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    public AlbumsHubItem(IndexedMediaItem item)
    {
        Path = item.Path;
        Title = item.Title ?? item.Name;
        Artist = item.Artist;
        Album = item.Album;
        Genre = item.Genre;
        Year = item.Year;
        Modified = item.Modified;
        Subtitle = string.Join(" - ", new[] { item.Artist, item.Album }.Where(s => !string.IsNullOrEmpty(s)));
    }

    // Set once by the page after the card is realized. Never written to disk.
    public ImageSource? ArtSource { get; private set; }

    public async Task LoadArtAsync()
    {
        if (ArtSource is not null) return;
        ArtSource = await AlbumArtLoader.LoadAsync(Path);
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(ArtSource)));
    }

    public string Path { get; }

    public string Title { get; }

    public string? Artist { get; }

    public string? Album { get; }

    public string? Genre { get; }

    public uint Year { get; }

    public DateTimeOffset Modified { get; }

    public string Subtitle { get; }
}
