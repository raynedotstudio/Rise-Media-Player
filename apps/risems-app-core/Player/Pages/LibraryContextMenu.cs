using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Rise.App.Player.Extensions;
using Rise.App.Player.Services;
using Windows.Foundation;

namespace Rise.App.Player;

// Right-click menus for songs, albums and artists in the library hub grids and lists and on the detail pages.
public static class LibraryContextMenu
{
    // Shows the menu for the item under the pointer. The item's container carries the entry as its DataContext.
    public static void Show(object? originalSource, UIElement anchor, Point position, LibraryHubKind kind, PlayerViewModel viewModel, Action<string>? showAlbum, Action<string>? showArtist)
    {
        if (FindEntry(originalSource) is not { } entry) return;
        var flyout = Build(entry, kind, viewModel, showAlbum, showArtist, HostWindowHandle(anchor));
        flyout.ShowAt(anchor, new FlyoutShowOptions { Position = position });
    }

    // The share sheet must be owned by the window the user clicked in, which may be the hub window rather than the shell.
    private static IntPtr HostWindowHandle(UIElement anchor) =>
        ActiveHubWindowHandle != IntPtr.Zero ? ActiveHubWindowHandle : App.CurrentWindowHandle;

    // Set by the content hub window so share sheets are owned by the window the user is actually using.
    internal static IntPtr ActiveHubWindowHandle { get; set; }

    private static LibraryHubEntry? FindEntry(object? source)
    {
        for (var current = source as DependencyObject; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is FrameworkElement { DataContext: LibraryHubEntry entry }) return entry;
        }
        return null;
    }

    public static MenuFlyout Build(LibraryHubEntry entry, LibraryHubKind kind, PlayerViewModel viewModel, Action<string>? showAlbum = null, Action<string>? showArtist = null, IntPtr owner = default)
    {
        var flyout = new MenuFlyout();
        var isVideo = kind == LibraryHubKind.Videos;
        var isSong = kind == LibraryHubKind.Songs;
        var isAlbum = kind == LibraryHubKind.Albums;
        var isArtist = kind == LibraryHubKind.Artists;

        flyout.Items.Add(Item(isSong || isVideo ? "Play" : "Play all", "\uE768", () => _ = viewModel.OpenAsync(entry.Paths, scanFolder: false)));
        if (!isSong && !isVideo) flyout.Items.Add(Item("Shuffle", "\uE8B1", () => _ = viewModel.OpenShuffledAsync(entry.Paths)));
        flyout.Items.Add(Disabled("Play next", "\uE7C9"));
        flyout.Items.Add(new MenuFlyoutSeparator());

        var addTo = new MenuFlyoutSubItem { Text = "Add to", Icon = new FontIcon { Glyph = "\uE710" } };
        addTo.Items.Add(Item("Queue", "\uE8FD", () => viewModel.EnqueuePaths(entry.Paths, playNext: false)));
        addTo.Items.Add(new MenuFlyoutSeparator());
        addTo.Items.Add(Disabled("New playlist", "\uE93C"));
        flyout.Items.Add(addTo);
        if (isSong || isVideo) flyout.Items.Add(Item("Share", "\uE72D", () => _ = ShareService.ShareFileAsync(owner != IntPtr.Zero ? owner : App.CurrentWindowHandle, entry.Paths[0], entry.Title)));
        else flyout.Items.Add(Disabled("Share", "\uE72D"));
        flyout.Items.Add(new MenuFlyoutSeparator());

        if (isSong)
        {
            if (showAlbum is not null) flyout.Items.Add(Item("Show album", "\uE93C", () => showAlbum(entry.Album)));
            if (showArtist is not null) flyout.Items.Add(Item("Show artist", "\uE77B", () => showArtist(entry.Artist)));
            flyout.Items.Add(new MenuFlyoutSeparator());
        }
        else if (isAlbum)
        {
            if (showArtist is not null) flyout.Items.Add(Item("Show artist", "\uE77B", () => showArtist(entry.Artist)));
            flyout.Items.Add(new MenuFlyoutSeparator());
        }

        flyout.Items.Add(Item("Show in File Explorer", "\uED25", () => ShellLauncher.RevealInExplorer(entry.Paths[0])));
        if (isSong || isVideo)
        {
            // Only offered when Advanced Metadata Manager is installed, since it provides the properties window.
            if (ExtensionRegistry.CanOpenProperties)
                flyout.Items.Add(Item(isSong ? "Song properties" : "Video properties", Icons.Properties, () => _ = ExtensionRegistry.OpenPropertiesForPathAsync(entry.Paths[0])));
        }
        else if (isAlbum) flyout.Items.Add(Disabled("Album properties", "\uE946"));
        else if (showArtist is not null) flyout.Items.Add(Item("Artist info", Icons.Info, () => showArtist(entry.Title)));
        else flyout.Items.Add(Disabled("Artist info", "\uE946"));

        if (isArtist) flyout.Items.Add(Disabled("Artist properties", "\uE946"));
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(Disabled("Show more options", "\uE712"));
        flyout.Items.Add(Disabled("Remove...", "\uE74D"));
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
