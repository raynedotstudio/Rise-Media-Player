using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Rise.App.Player.Extensions;
using Rise.App.Player.Services;
using System;
using System.Linq;

namespace Rise.App.Player;

public sealed partial class WelcomePage : UserControl
{
    private PlayerViewModel? viewModel;

    public event EventHandler? GetStartedRequested;

    private const double WideLayoutMinWidth = 720;

    public WelcomePage()
    {
        InitializeComponent();
        SizeChanged += (_, e) => ApplyLayout(e.NewSize.Width);
        Loaded += (_, _) => ApplyLayout(ActualWidth);
    }

    // Two columns when wide enough, otherwise the extensions panel stacks below the hero.
    private void ApplyLayout(double width)
    {
        var wide = width >= WideLayoutMinWidth;
        SecondColumn.Width = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Grid.SetColumn(ExtensionsPanel, wide ? 1 : 0);
        Grid.SetRow(ExtensionsPanel, wide ? 0 : 1);
        ExtensionsPanel.Margin = wide ? new Thickness(0) : new Thickness(0, 32, 0, 0);
        HeroPanel.Margin = wide ? new Thickness(0, 0, 32, 0) : new Thickness(0);
    }

    // Binds the extension list to the view model. Must be called before the page is shown.
    internal void Initialize(PlayerViewModel model)
    {
        if (viewModel != null) viewModel.LyricsChanged -= OnExtensionsChanged;
        viewModel = model;
        viewModel.LyricsChanged += OnExtensionsChanged;
        Unloaded += (_, _) => viewModel.LyricsChanged -= OnExtensionsChanged;
        RefreshExtensions();
    }

    private void OnExtensionsChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(RefreshExtensions);

    private void RefreshExtensions()
    {
        var items = ExtensionStore.ListInstalled()
            .Select(m => new ExtensionItem(m))
            .ToList();
        ExtensionList.ItemsSource = items;
        NoExtensionsText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnGetStartedClick(object sender, RoutedEventArgs e)
    {
        PlayerSettings.SaveHasSeenWelcome();
        GetStartedRequested?.Invoke(this, EventArgs.Empty);
    }

    // Same install menu as Settings: catalogue packages first, then a local import.
    private async void OnInstallExtensionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement anchor || viewModel == null) return;
        var flyout = new MenuFlyout();
        var entries = await ExtensionStore.FetchCatalogAsync();
        var installed = ExtensionStore.ListInstalled().ToDictionary(m => m.Id, m => m.Version, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (installed.TryGetValue(entry.Id, out var currentVersion)
                && !ExtensionStore.IsNewerVersion(entry.Version, currentVersion)) continue;

            var label = string.IsNullOrEmpty(entry.Version) ? entry.Name : $"{entry.Name} {entry.Version}";
            var item = new MenuFlyoutItem { Text = label, Tag = entry };
            var glyph = ExtensionManifest.ToGlyph(entry.Glyph);
            if (glyph is not null) item.Icon = new FontIcon { Glyph = glyph };
            item.Click += OnCatalogItemClick;
            flyout.Items.Add(item);
        }
        if (entries.Count > 0) flyout.Items.Add(new MenuFlyoutSeparator());

        var import = new MenuFlyoutItem { Text = Strings.Get("Settings_ImportLocalExtension.Text") };
        import.Click += OnImportLocalClick;
        flyout.Items.Add(import);

        flyout.ShowAt(anchor);
    }

    private async void OnCatalogItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: CatalogEntry entry } || viewModel == null) return;
        if (!await ExtensionDialogs.ConfirmInstallAsync(XamlRoot, entry.Name, entry.Version)) return;
        await viewModel.InstallFromCatalogAsync(entry);
    }

    private async void OnImportLocalClick(object sender, RoutedEventArgs e)
    {
        if (viewModel == null) return;
        var path = await ExtensionStore.PickPackageAsync(App.CurrentWindowHandle);
        if (path == null) return;

        var manifest = ExtensionStore.ReadLocalPackage(path);
        if (manifest == null)
        {
            viewModel.Error = Strings.Get("Settings_InvalidPackage.Text");
            return;
        }
        if (!await ExtensionDialogs.ConfirmInstallAsync(XamlRoot, manifest.Name, manifest.Version)) return;
        viewModel.InstallLocalExtension(path);
    }

    private async void OnRemoveExtensionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id } || viewModel == null) return;
        await ExtensionDialogs.ConfirmRemoveAsync(XamlRoot, viewModel, id);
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
