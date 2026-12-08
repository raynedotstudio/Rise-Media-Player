using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System;
using System.Linq;
using Windows.UI;
using Rise.App.Player.Extensions;
using Rise.App.Player.Services;

namespace Rise.App.Player;

public sealed partial class SettingsPersonalisePage : UserControl
{
    private bool initializing;

    public SettingsPersonalisePage()
    {
        InitializeComponent();
    }

    public PlayerViewModel ViewModel { get; set; } = null!;

    internal SettingsViewModel Settings { get; set; } = null!;

    internal void SetInitializing(bool value) => initializing = value;

    internal void SyncFromState()
    {
        AddPluginCard.Command = ViewModel.AddMpvPluginCommand;
        OpenPluginsFolderCard.Command = ViewModel.OpenMpvPluginsFolderCommand;
        ConsoleCard.Command = ViewModel.RequestAdvancedConsoleCommand;
        ConsoleCard.IsEnabled = ViewModel.CanUseAdvanced;
        LoadLyricsSettings();
        initializing = true;
        try
        {
            SelectByTag(ThemeCombo, PlayerSettings.LoadTheme().ToString());
            SelectByTag(BackdropCombo, PlayerSettings.LoadNowPlayingBackdrop());
            SelectByTag(VisualisationCombo, ViewModel.Visualisation.ToString());
            VisualiserModeToggle.IsOn = ViewModel.VisualiserMode;
            SelectByTag(VisualiserColourSourceCombo, PlayerSettings.LoadVisualiserColourSource());
            RebuildCustomColourSwatches();
            AdvancedModeToggle.IsOn = PlayerSettings.LoadAdvancedMode();

            var (ammMenu, ammProps, ammConv) = PlayerSettings.LoadAmmContextMenu();
            AmmShowMenuToggle.IsOn = ammMenu;
            AmmShowPropertiesToggle.IsOn = ammProps;
            AmmShowConvertToggle.IsOn = ammConv;
            AmmShowPropertiesToggle.IsEnabled = ammMenu;
            AmmShowConvertToggle.IsEnabled = ammMenu;
        }
        finally
        {
            initializing = false;
        }
    }

    // Re-reads the lyrics extension state so the section greys out or enables after an install or removal.
    internal void RefreshLyricsExtensionState() => LoadLyricsSettings();

    internal void ApplyComponentStates(bool visualiserInstalled)
    {
        foreach (var child in VisualiserSection.Children)
        {
            if (child is Control control) control.IsEnabled = visualiserInstalled;
            else if (child is UIElement element) element.Opacity = visualiserInstalled ? 1 : 0.4;
        }
    }

    internal void ResetFromDefaults()
    {
        PlayerSettings.SaveAdvancedMode(false);
        _ = ResetLyricsSettingsAsync();
    }

    private async System.Threading.Tasks.Task ResetLyricsSettingsAsync()
    {
        if (!ExtensionRegistry.Handles(LyricsSettingsRequests.Reset)) return;
        await ExtensionRegistry.InvokeFirst(LyricsSettingsRequests.Reset);
        LoadLyricsSettings();
    }

    // Values come from the lyrics extension, which stores them. Greyed out until it is installed.
    private async void LoadLyricsSettings()
    {
        bool loaded = ExtensionRegistry.Handles(LyricsSettingsRequests.Get);
        LyricsSection.Opacity = loaded ? 1 : 0.5;
        LyricsSection.IsHitTestVisible = loaded;
        if (!loaded) return;
        var element = await ExtensionRegistry.InvokeFirst(LyricsSettingsRequests.Get);
        if (element is not { } values) return;
        initializing = true;
        try
        {
            LyricsInternetToggle.IsOn = ReadBool(values, "internetFallback");
            LyricsUnisonCheck.IsChecked = ReadBool(values, "unison");
            LyricsLrclibCheck.IsChecked = ReadBool(values, "lrclib");
            LyricsEmbedToggle.IsOn = ReadBool(values, "embed");
        }
        finally
        {
            initializing = false;
        }
    }

    private static bool ReadBool(System.Text.Json.JsonElement values, string name) =>
        values.TryGetProperty(name, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.True;

    private void SaveLyricsSettings(string name, bool value)
    {
        if (initializing) return;
        if (!ExtensionRegistry.Handles(LyricsSettingsRequests.Set)) return;
        var values = new System.Text.Json.Nodes.JsonObject { [name] = value };
        var payload = System.Text.Json.JsonSerializer.SerializeToElement(values);
        _ = ExtensionRegistry.InvokeFirst(LyricsSettingsRequests.Set, payload);
    }

    private void OnLyricsInternetToggled(object sender, RoutedEventArgs e) =>
        SaveLyricsSettings("internetFallback", LyricsInternetToggle.IsOn);

    private void OnLyricsUnisonChecked(object sender, RoutedEventArgs e) =>
        SaveLyricsSettings("unison", LyricsUnisonCheck.IsChecked == true);

    private void OnLyricsLrclibChecked(object sender, RoutedEventArgs e) =>
        SaveLyricsSettings("lrclib", LyricsLrclibCheck.IsChecked == true);

    private void OnLyricsEmbedToggled(object sender, RoutedEventArgs e) =>
        SaveLyricsSettings("embed", LyricsEmbedToggle.IsOn);

    private void OnThemeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || ThemeCombo.SelectedItem is not ComboBoxItem item) return;
        var tag = item.Tag?.ToString();
        if (string.IsNullOrEmpty(tag) || !Enum.TryParse<ElementTheme>(tag, out var theme)) return;
        PlayerSettings.SaveTheme(theme);
        ThemeChanged?.Invoke(theme);
    }

    internal event Action<ElementTheme>? ThemeChanged;

    private void OnBackdropSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || BackdropCombo.SelectedItem is not ComboBoxItem item) return;
        var tag = item.Tag?.ToString();
        if (!string.IsNullOrEmpty(tag))
        {
            PlayerSettings.SaveNowPlayingBackdrop(tag);
            ViewModel.NotifyBackdropChanged();
        }
    }

    private async void OnVisualisationSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || VisualisationCombo.SelectedItem is not ComboBoxItem item) return;
        var tag = item.Tag?.ToString();
        if (!string.IsNullOrEmpty(tag))
        {
            try { await ViewModel.ChangeVisualisationCommand.ExecuteAsync(tag); }
            catch { }
        }
    }

    private void OnVisualiserModeToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        ViewModel.VisualiserMode = VisualiserModeToggle.IsOn;
    }

    private void OnAdvancedModeToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        PlayerSettings.SaveAdvancedMode(AdvancedModeToggle.IsOn);
    }

    private void OnAmmContextMenuToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        bool menuOn = AmmShowMenuToggle.IsOn;
        AmmShowPropertiesToggle.IsEnabled = menuOn;
        AmmShowConvertToggle.IsEnabled = menuOn;
        PlayerSettings.SaveAmmContextMenu(
            menuOn,
            AmmShowPropertiesToggle.IsOn,
            AmmShowConvertToggle.IsOn);
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            try { ShellContextMenuRegistrar.Register(); }
            catch { }
        });
    }

    private void OnVisualiserColourSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || VisualiserColourSourceCombo.SelectedItem is not ComboBoxItem item) return;
        var source = item.Tag?.ToString() ?? "AlbumArt";
        PlayerSettings.SaveVisualiserColourSource(source);
        CustomColoursCard.Visibility = (source == "Custom").ToVisibility();
        ViewModel.RefreshVisualiserPalette();
    }

    private void OnAddCustomColourClick(object sender, RoutedEventArgs e)
    {
        var list = PlayerSettings.LoadCustomVisualiserColours();
        if (list.Count >= 8) return;
        list.Add("#FF3B30");
        PlayerSettings.SaveCustomVisualiserColours(list);
        RebuildCustomColourSwatches();
        ViewModel.RefreshVisualiserPalette();
    }

    internal void RebuildCustomColourSwatches()
    {
        CustomColourSwatches.Children.Clear();
        var colours = PlayerSettings.LoadCustomVisualiserColours();
        CustomColoursCard.Visibility = (PlayerSettings.LoadVisualiserColourSource() == "Custom").ToVisibility();
        AddCustomColourButton.IsEnabled = colours.Count < 8;
        for (var i = 0; i < colours.Count; i++)
        {
            var index = i;
            var colour = new SolidColorBrush(ParseHexColor(colours[i]));
            var swatch = new Button
            {
                Padding = new Thickness(0),
                Width = 36,
                Height = 36,
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80)),
                Background = colour,
                Content = null,
            };
            swatch.Click += (_, _) => OpenCustomColourPicker(index, swatch);

            var removeItem = new MenuFlyoutItem { Text = "Remove", Icon = new FontIcon { Glyph = "\uE74D" }, IsEnabled = colours.Count > 1 };
            removeItem.Click += (_, _) => RemoveCustomColour(index);
            swatch.ContextFlyout = new MenuFlyout { Items = { removeItem } };

            var remove = new Button
            {
                Content = new FontIcon { Glyph = "\uE711", FontSize = 10 },
                Width = 20,
                Height = 20,
                Padding = new Thickness(0),
                MinWidth = 0,
                MinHeight = 0,
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(0, -6, -6, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                IsEnabled = colours.Count > 1,
            };
            remove.Click += (_, _) => RemoveCustomColour(index);

            var cell = new Grid { Width = 36, Height = 36 };
            cell.Children.Add(swatch);
            cell.Children.Add(remove);
            CustomColourSwatches.Children.Add(cell);
        }
    }

    private void RemoveCustomColour(int index)
    {
        var list = PlayerSettings.LoadCustomVisualiserColours();
        if (list.Count <= 1 || index < 0 || index >= list.Count) return;
        list.RemoveAt(index);
        PlayerSettings.SaveCustomVisualiserColours(list);
        RebuildCustomColourSwatches();
        ViewModel.RefreshVisualiserPalette();
    }

    private void OpenCustomColourPicker(int index, Button anchor)
    {
        var colours = PlayerSettings.LoadCustomVisualiserColours();
        var picker = new ColorPicker
        {
            IsAlphaEnabled = false,
            IsColorChannelTextInputVisible = false,
            IsHexInputVisible = true,
            Color = ParseHexColor(colours[index]),
        };
        var flyout = new Flyout { Content = picker };
        picker.ColorChanged += (_, args) =>
        {
            var list = PlayerSettings.LoadCustomVisualiserColours();
            list[index] = $"#{args.NewColor.R:X2}{args.NewColor.G:X2}{args.NewColor.B:X2}";
            PlayerSettings.SaveCustomVisualiserColours(list);
            RebuildCustomColourSwatches();
            ViewModel.RefreshVisualiserPalette();
        };
        flyout.ShowAt(anchor);
    }

    private static Color ParseHexColor(string hex)
    {
        var text = hex.TrimStart('#');
        return Color.FromArgb(0xFF,
            Convert.ToByte(text[..2], 16),
            Convert.ToByte(text[2..4], 16),
            Convert.ToByte(text[4..6], 16));
    }

    internal static void SelectByTag(ComboBox combo, string tag)
    {
        foreach (var item in combo.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag?.ToString() == tag)
            {
                combo.SelectedItem = item;
                return;
            }
        }
    }
}