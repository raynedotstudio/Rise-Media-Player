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
        var filtered = Filter(viewModel.LibraryIndexer.Items, category).ToList();
        var indexed = viewModel.LibraryIndexer.LastIndexed?.ToLocalTime().ToString("g") ?? "never";

        if (GroupBy(category) is { } groupKey)
        {
            var groups = filtered
                .GroupBy(i => groupKey(i), StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => new LibraryDebugGroupRow(g.Key, g.Count()))
                .ToList();

            ItemList.HeaderTemplate = null;
            ItemList.ItemTemplate = (DataTemplate)Resources["GroupTemplate"];
            ItemList.ItemsSource = groups;
            CountText.Text = $"{groups.Count} {category} from {filtered.Count} file(s). Indexed {indexed}.";
            return;
        }

        var rows = filtered
            .OrderBy(i => i.Artist ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.Album ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.Title ?? i.Name, StringComparer.OrdinalIgnoreCase)
            .Select(i => new LibraryDebugRow(i))
            .ToList();

        ItemList.HeaderTemplate = (DataTemplate)Resources["FileHeaderTemplate"];
        ItemList.ItemTemplate = (DataTemplate)Resources["RowTemplate"];
        ItemList.ItemsSource = rows;
        CountText.Text = $"{rows.Count} item(s) in {category}. Indexed {indexed}.";
    }

    // Returns the field to group by for categories that show one entry per name, or null for file-level views.
    private static Func<IndexedMediaItem, string>? GroupBy(string category) => category switch
    {
        "albums" => i => i.Album!,
        "artists" => i => i.Artist!,
        "genres" => i => i.Genre!,
        _ => null,
    };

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
