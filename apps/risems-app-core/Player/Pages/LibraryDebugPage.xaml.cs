using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml.Controls;

namespace Rise.App.Player;

public sealed partial class LibraryDebugPage : UserControl
{
    private readonly PlayerViewModel viewModel;
    private readonly Dictionary<string, Func<UserControl>> pages;

    public LibraryDebugPage(PlayerViewModel viewModel)
    {
        this.viewModel = viewModel;
        pages = new Dictionary<string, Func<UserControl>>
        {
            ["songs"] = () => new HubSongsPage(viewModel),
            ["albums"] = () => new HubAlbumsPage(viewModel),
            ["artists"] = () => new HubArtistsPage(viewModel),
            ["genres"] = () => new HubGenresPage(viewModel),
            ["videos"] = () => new HubVideosPage(viewModel),
        };
        InitializeComponent();
        CategoryNav.SelectedItem = CategoryNav.MenuItems[0];
    }

    private void OnCategoryChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem { Tag: string tag } || !pages.TryGetValue(tag, out var create)) return;
        CategoryFrame.Content = create();
    }
}
