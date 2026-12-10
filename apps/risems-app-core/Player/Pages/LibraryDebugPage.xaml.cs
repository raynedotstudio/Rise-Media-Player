using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Rise.Library;

namespace Rise.App.Player;

public sealed partial class LibraryDebugPage : UserControl
{
    private readonly PlayerViewModel viewModel;

    public LibraryDebugPage(PlayerViewModel viewModel)
    {
        this.viewModel = viewModel;
        InitializeComponent();
        viewModel.LibraryIndexer.IndexChanged += OnIndexChanged;
        Unloaded += (_, _) => viewModel.LibraryIndexer.IndexChanged -= OnIndexChanged;
        CategoryNav.SelectedItem = CategoryNav.MenuItems[0];
    }

    private void OnIndexChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(Refresh);
    }

    private void OnCategoryChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        Refresh();
    }

    private void Refresh()
    {
        var category = (CategoryNav.SelectedItem as NavigationViewItem)?.Tag as string ?? "songs";
        var items = Filter(viewModel.LibraryIndexer.Items, category)
            .OrderBy(i => i.Artist ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.Album ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.Title ?? i.Name, StringComparer.OrdinalIgnoreCase)
            .Select(i => new LibraryDebugRow(i))
            .ToList();

        ItemList.ItemsSource = items;
        CountText.Text = $"{items.Count} item(s) in {category}. Indexed {viewModel.LibraryIndexer.LastIndexed?.ToLocalTime().ToString("g") ?? "never"}.";
    }

    private static IEnumerable<IndexedMediaItem> Filter(IReadOnlyList<IndexedMediaItem> items, string category) => category switch
    {
        "videos" => items.Where(i => LibraryDebugRow.IsVideoExtension(i.Extension)),
        "songs" => items.Where(i => !LibraryDebugRow.IsVideoExtension(i.Extension)),
        "albums" => items.Where(i => !LibraryDebugRow.IsVideoExtension(i.Extension) && !string.IsNullOrWhiteSpace(i.Album)),
        "artists" => items.Where(i => !LibraryDebugRow.IsVideoExtension(i.Extension) && !string.IsNullOrWhiteSpace(i.Artist)),
        "genres" => items.Where(i => !LibraryDebugRow.IsVideoExtension(i.Extension) && !string.IsNullOrWhiteSpace(i.Genre)),
        _ => items,
    };

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not LibraryDebugRow row) return;
        _ = viewModel.OpenAsync(new[] { row.FilePath }, scanFolder: false);
    }
}
