using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Threading.Tasks;
using Rise.App.Player.Extensions;
using Rise.App.Player.Services;
using Rise.App.Player.ViewModels;

namespace Rise.App.Player;

public sealed partial class SettingsExtensionsPage : UserControl
{
    private ExtensionsSettingsViewModel viewModel = null!;

    public SettingsExtensionsPage()
    {
        InitializeComponent();
    }

    internal ExtensionsSettingsViewModel ViewModel
    {
        get => viewModel;
        set
        {
            viewModel = value;
            Bindings.Update();
        }
    }

    // Loads the list each time the page is shown, so it reflects installs and removals made elsewhere.
    internal void Refresh() => viewModel.Run(viewModel.RefreshAsync);

    private void OnImportLocalClick(object sender, RoutedEventArgs e)
    {
        viewModel.Run(() => viewModel.Catalog.ImportLocalAsync(XamlRoot));
    }

    private void OnInstallRequested(object? sender, ExtensionListItem item)
    {
        viewModel.Run(async () =>
        {
            if (!await ExtensionDialogs.ConfirmInstallAsync(XamlRoot, item.Name, item.CatalogEntry!.Version)) return;
            await viewModel.InstallAsync(item);
        });
    }

    private void OnRemoveRequested(object? sender, ExtensionListItem item)
    {
        viewModel.Run(async () =>
        {
            if (!await ExtensionDialogs.ConfirmRemoveAsync(XamlRoot, viewModel.Catalog, item.Id)) return;
            await viewModel.RefreshAsync();
        });
    }
}
