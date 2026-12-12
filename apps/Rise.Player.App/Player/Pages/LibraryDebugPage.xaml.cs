using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml.Controls;
using Rise.App.Player.Hub;
using Rise.App.Player.Services;

namespace Rise.App.Player;

public sealed partial class LibraryDebugPage : UserControl
{
    private readonly IContentHubHost viewModel;
    private readonly Dictionary<string, Func<UserControl>> pages;

    internal LibraryDebugPage(IContentHubHost viewModel, IPlayerSettings settings)
    {
        this.viewModel = viewModel;
        pages = new Dictionary<string, Func<UserControl>>
        {
            ["songs"] = () => new HubSongsPage(viewModel),
            ["albums"] = () => new HubAlbumsPage(viewModel, settings),
            ["artists"] = () => new HubArtistsPage(viewModel, settings),
            ["genres"] = () => new HubGenresPage(viewModel),
            ["videos"] = () => new HubVideosPage(viewModel, settings),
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
