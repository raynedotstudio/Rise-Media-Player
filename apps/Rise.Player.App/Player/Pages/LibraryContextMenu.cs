using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Rise.App.Player.Extensions;
using Rise.App.Player.Hub;
using Rise.App.Player.Services;
using Rise.Library;
using Windows.Foundation;

namespace Rise.App.Player;

// Right-click menus for songs, albums and artists in the library hub grids and lists and on the detail pages.
public static class LibraryContextMenu
{
    // Shows the menu for the item under the pointer. The item's container carries the entry as its DataContext.
    public static void Show(object? originalSource, UIElement anchor, Point position, LibraryHubKind kind, IContentHubHost viewModel, Action<string>? showAlbum, Action<string>? showArtist)
    {
        if (FindEntry(originalSource) is not { } entry) return;
        var flyout = Build(entry, kind, viewModel, showAlbum, showArtist);
        flyout.ShowAt(anchor, new FlyoutShowOptions { Position = position });
    }

    private static LibraryHubEntry? FindEntry(object? source)
    {
        for (var current = source as DependencyObject; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is FrameworkElement { DataContext: LibraryHubEntry entry }) return entry;
        }
        return null;
    }

    private static MenuFlyout Build(LibraryHubEntry entry, LibraryHubKind kind, IContentHubHost viewModel, Action<string>? showAlbum, Action<string>? showArtist)
    {
        var flyout = new MenuFlyout();
        var isVideo = kind == LibraryHubKind.Videos;
        var isSong = kind == LibraryHubKind.Songs;
        var isAlbum = kind == LibraryHubKind.Albums;
        var isArtist = kind == LibraryHubKind.Artists;

        flyout.Items.Add(Item(Strings.Get(isSong || isVideo ? "Menu_Play.Text" : "Menu_PlayAll.Text"), "\uE768", () => viewModel.Run(() => viewModel.OpenAsync(entry.Paths, scanFolder: false))));
        if (!isSong && !isVideo) flyout.Items.Add(Item(Strings.Get("Menu_Shuffle.Text"), "\uE8B1", () => viewModel.Run(() => viewModel.OpenShuffledAsync(entry.Paths))));
        flyout.Items.Add(Disabled(Strings.Get("Menu_PlayNext.Text"), "\uE7C9"));
        flyout.Items.Add(new MenuFlyoutSeparator());

        var addTo = new MenuFlyoutSubItem { Text = Strings.Get("Menu_AddTo.Text"), Icon = new FontIcon { Glyph = "\uE710" } };
        addTo.Items.Add(Item(Strings.Get("Menu_Queue.Text"), "\uE8FD", () => viewModel.EnqueuePaths(entry.Paths, playNext: false)));
        addTo.Items.Add(new MenuFlyoutSeparator());
        addTo.Items.Add(Disabled(Strings.Get("Menu_NewPlaylist.Text"), "\uE93C"));
        flyout.Items.Add(addTo);
        if (isSong || isVideo) flyout.Items.Add(Item(Strings.Get("Menu_Share.Text"), "\uE72D", () => viewModel.Run(() => viewModel.ShareFileAsync(entry.Paths[0], entry.Title))));
        else flyout.Items.Add(Disabled(Strings.Get("Menu_Share.Text"), "\uE72D"));
        flyout.Items.Add(new MenuFlyoutSeparator());

        if (isSong)
        {
            if (showAlbum is not null) flyout.Items.Add(Item(Strings.Get("Menu_ShowAlbum.Text"), "\uE93C", () => showAlbum(entry.Album)));
            if (showArtist is not null) flyout.Items.Add(Item(Strings.Get("Menu_ShowArtist.Text"), "\uE77B", () => showArtist(entry.Artist)));
            flyout.Items.Add(new MenuFlyoutSeparator());
        }
        else if (isAlbum)
        {
            if (showArtist is not null) flyout.Items.Add(Item(Strings.Get("Menu_ShowArtist.Text"), "\uE77B", () => showArtist(entry.Artist)));
            flyout.Items.Add(new MenuFlyoutSeparator());
        }

        flyout.Items.Add(Item(Strings.Get("Menu_ShowInFileExplorer.Text"), "\uED25", () => viewModel.RevealInExplorer(entry.Paths[0])));
        if (isSong || isVideo)
        {
            // Only offered when Advanced Metadata Manager is installed, since it provides the properties window.
            if (viewModel.CanOpenProperties)
                flyout.Items.Add(Item(Strings.Get(isSong ? "Menu_SongProperties.Text" : "Menu_VideoProperties.Text"), Icons.Properties, () => viewModel.Run(() => viewModel.OpenPropertiesAsync(entry.Paths[0]))));
        }
        else if (isAlbum) flyout.Items.Add(Disabled(Strings.Get("Menu_AlbumProperties.Text"), "\uE946"));
        else if (showArtist is not null) flyout.Items.Add(Item(Strings.Get("Menu_ArtistInfo.Text"), Icons.Info, () => showArtist(entry.Title)));
        else flyout.Items.Add(Disabled(Strings.Get("Menu_ArtistInfo.Text"), "\uE946"));

        if (isArtist) flyout.Items.Add(Disabled(Strings.Get("Menu_ArtistProperties.Text"), "\uE946"));
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(Disabled(Strings.Get("Menu_ShowMoreOptions.Text"), "\uE712"));
        flyout.Items.Add(Disabled(Strings.Get("Menu_Remove.Text"), "\uE74D"));
        RemoveRedundantSeparators(flyout);
        return flyout;
    }

    // Drops separators that lead the menu or follow another separator, which can happen when optional items are skipped.
    private static void RemoveRedundantSeparators(MenuFlyout flyout)
    {
        var items = flyout.Items;
        for (var i = items.Count - 1; i >= 0; i--)
        {
            if (items[i] is not MenuFlyoutSeparator) continue;
            if (i == 0 || items[i - 1] is MenuFlyoutSeparator) items.RemoveAt(i);
        }
    }

    private static MenuFlyoutItem Item(string text, string glyph, Action onClick)
    {
        var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
        item.Click += (_, _) => onClick();
        return item;
    }

    private static MenuFlyoutItem Disabled(string text, string glyph) =>
        new() { Text = text, Icon = new FontIcon { Glyph = glyph }, IsEnabled = false };
}
