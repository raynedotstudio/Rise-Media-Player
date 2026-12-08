using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Rise.App.Player.Extensions;
using Rise.App.Player.Services;
using Rise.App.Player.ViewModels;
using System;
using System.Linq;

namespace Rise.App.Player;

public sealed partial class WelcomePage : UserControl
{
    private ExtensionCatalogViewModel? catalog;

    public event EventHandler? GetStartedRequested;

    public WelcomePage()
    {
        InitializeComponent();
    }

    // Binds the extension list to the view model. Must be called before the page is shown.
    internal void Initialize(PlayerViewModel model)
    {
        catalog = new ExtensionCatalogViewModel(model);
        RefreshExtensions();
    }


    private void RefreshExtensions()
    {
        var items = ExtensionStore.ListInstalled()
            .Select(m => new ExtensionItem(m))
            .ToList();
        ExtensionList.ItemsSource = items;
        NoExtensionsText.Visibility = (items.Count == 0).ToVisibility();
    }

    private void OnGetStartedClick(object sender, RoutedEventArgs e)
    {
        PlayerSettings.SaveHasSeenWelcome();
        GetStartedRequested?.Invoke(this, EventArgs.Empty);
    }

    private async void OnInstallExtensionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement anchor || catalog == null) return;
        var flyout = await ExtensionDialogs.BuildInstallFlyoutAsync(catalog, OnCatalogItemClick, OnImportLocalClick);
        flyout.ShowAt(anchor);
    }

    private async void OnCatalogItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: CatalogEntry entry } || catalog == null) return;
        if (!await ExtensionDialogs.ConfirmInstallAsync(XamlRoot, entry.Name, entry.Version)) return;
        await catalog.InstallFromCatalogAsync(entry);
    }

    private async void OnImportLocalClick(object sender, RoutedEventArgs e)
    {
        if (catalog == null) return;
        var path = await ExtensionStore.PickPackageAsync(App.CurrentWindowHandle);
        if (path == null) return;
        var manifest = catalog.ReadLocalPackage(path);
        if (manifest == null) return;
        if (!await ExtensionDialogs.ConfirmInstallAsync(XamlRoot, manifest.Name, manifest.Version)) return;
        catalog.InstallLocalExtension(path);
    }

    private async void OnRemoveExtensionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id } || catalog == null) return;
        await ExtensionDialogs.ConfirmRemoveAsync(XamlRoot, catalog, id);
    }
}

// One row in the welcome screen's extension list.
internal sealed record ExtensionItem(string Id, string Title, string Version, string Glyph)
{
    public ExtensionItem(ExtensionManifest manifest)
        : this(manifest.Id, manifest.Name, manifest.Version, ExtensionManifest.ToGlyph(manifest.Glyph) ?? "\uE74C")
    {
    }
}
