using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Rise.App.Player.Services;

namespace Rise.App.Player;

public sealed partial class SettingsPlaybackPage : UserControl
{
    private static readonly (string Name, string Hex)[] SubtitleColours =
    [
        ("White", "#FFFFFF"),
        ("Yellow", "#FFFF00"),
        ("Black", "#000000"),
        ("Grey", "#808080"),
        ("Red", "#FF0000"),
        ("Blue", "#0000FF"),
    ];

    private bool initializing;
    private bool crossfadeInitializing;

    public SettingsPlaybackPage()
    {
        InitializeComponent();
    }

    public PlayerViewModel ViewModel { get; set; } = null!;

    internal void SyncFromState()
    {
        OpenEqualiserCard.Command = ViewModel.OpenEqualiserCommand;
        initializing = true;
        try
        {
            PreservePitchToggle.IsOn = ViewModel.IsPitchPreserved;
            CrossfadeToggle.IsOn = PlayerSettings.LoadCrossfadeEnabled();
            InitializeCrossfadeLengthCombo(PlayerSettings.LoadCrossfadeSeconds());
            SelectByTag(SoundProfileCombo, ViewModel.SoundProfile.ToString());
            SyncSubtitleControls(PlayerSettings.LoadSubtitleStyle());
        }
        finally
        {
            initializing = false;
        }
    }

    internal void ApplyComponentStates(bool equaliserInstalled) =>
        EqualiserSection.Visibility = equaliserInstalled ? Visibility.Visible : Visibility.Collapsed;

    internal void SetPitchPreservedDisplay(bool on) => PreservePitchToggle.IsOn = on;

    internal void SetSoundProfileTag(string tag) => SelectByTag(SoundProfileCombo, tag);

    internal void SetSubtitleStyleFromSettings() => SyncSubtitleControls(PlayerSettings.LoadSubtitleStyle());

    internal void SetInitializing(bool value) => initializing = value;
    // Subtitle font and colour controls must be filled before any change event can save the style.
    private void SyncSubtitleControls(PlayerSettings.SubtitleStyle style)
    {
        SubtitleSizeSlider.Value = style.FontSize;
        SubtitleShadowSlider.Value = style.ShadowDepth;
        SubtitleBackgroundOpacitySlider.Value = style.BackgroundOpacity;
        SubtitleBottomMarginSlider.Value = style.BottomMargin;
        SubtitlePaddingSlider.Value = style.Padding;
        SubtitleCornerRadiusSlider.Value = style.CornerRadius;
        SubtitleBlurSlider.Value = style.BlurRadius;
        FillFontCombo(style.FontFamily);
        SubtitleOutlineToggle.IsOn = style.Outline;
        SubtitleBackgroundToggle.IsOn = style.Background;
        UpdateSubtitleDependentControls();
        FillColourCombo(SubtitleTextColourCombo, style.TextColour);
        FillColourCombo(SubtitleOutlineColourCombo, style.OutlineColour);
        FillColourCombo(SubtitleBackgroundColourCombo, style.BackgroundColour);
        RefreshSubtitlePreview(style);
    }

    // Outline and background options only apply while their toggle is on.
    private void UpdateSubtitleDependentControls()
    {
        SubtitleOutlineColourCombo.IsEnabled = SubtitleOutlineToggle.IsOn;
        SubtitleBackgroundColourCombo.IsEnabled = SubtitleBackgroundToggle.IsOn;
        SubtitleBackgroundOpacitySlider.IsEnabled = SubtitleBackgroundToggle.IsOn;
    }

    // Font names come from the installed-font registry table; the empty entry means the default font.
    private void FillFontCombo(string selected)
    {
        SubtitleFontCombo.Items.Clear();
        SubtitleFontCombo.Items.Add(new ComboBoxItem { Content = Strings.Get("Settings_SubtitleFont_Default.Text"), Tag = "" });
        foreach (var family in InstalledFontFamilies())
            SubtitleFontCombo.Items.Add(new ComboBoxItem { Content = family, Tag = family });
        var index = 0;
        for (var i = 0; i < SubtitleFontCombo.Items.Count; i++)
        {
            if (string.Equals((SubtitleFontCombo.Items[i] as ComboBoxItem)?.Tag?.ToString(), selected, StringComparison.OrdinalIgnoreCase))
            {
                index = i;
                break;
            }
        }
        SubtitleFontCombo.SelectedIndex = index;
    }

    private static IEnumerable<string> InstalledFontFamilies()
    {
        var names = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
        try
        {
            using var fonts = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts");
            if (fonts is null) return names;
            foreach (var value in fonts.GetValueNames())
            {
                // Entries look like "Segoe UI Bold (TrueType)"; keep the family part only.
                var name = value;
                var open = name.IndexOf(" (", StringComparison.Ordinal);
                if (open > 0) name = name[..open];
                foreach (var style in new[] { " Bold", " Italic", " Light", " Semibold", " Black" })
                    if (name.EndsWith(style, StringComparison.Ordinal)) name = name[..^style.Length];
                if (name.Length > 0) names.Add(name);
            }
        }
        catch { }
        return names;
    }

    private static void FillColourCombo(ComboBox combo, string hex)
    {
        combo.Items.Clear();
        foreach (var (name, value) in SubtitleColours) combo.Items.Add(new ComboBoxItem { Content = name, Tag = value });
        SelectByTag(combo, hex);
    }

    internal static void SelectByTag(ComboBox combo, string tag)
    {
        for (var i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboBoxItem item && string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = i;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    private void InitializeCrossfadeLengthCombo(int seconds)
    {
        crossfadeInitializing = true;
        try
        {
            CrossfadeLengthCombo.Items.Clear();
            for (var s = PlayerSettings.MinCrossfadeSeconds; s <= PlayerSettings.MaxCrossfadeSeconds; s++)
                CrossfadeLengthCombo.Items.Add($"{s} s");
            CrossfadeLengthCombo.SelectedIndex = Math.Clamp(seconds, PlayerSettings.MinCrossfadeSeconds, PlayerSettings.MaxCrossfadeSeconds) - PlayerSettings.MinCrossfadeSeconds;
        }
        finally { crossfadeInitializing = false; }
    }

    private void OnCrossfadeToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        PlayerSettings.SaveCrossfadeEnabled(CrossfadeToggle.IsOn);
        ViewModel.ApplyCrossfadeSettings();
    }

    private void OnCrossfadeLengthChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || crossfadeInitializing || CrossfadeLengthCombo.SelectedIndex < 0) return;
        PlayerSettings.SaveCrossfadeSeconds(CrossfadeLengthCombo.SelectedIndex + PlayerSettings.MinCrossfadeSeconds);
        ViewModel.ApplyCrossfadeSettings();
    }

    private void OnSubtitleStyleChanged(object sender, RangeBaseValueChangedEventArgs e) => SaveSubtitleFromControls();

    private void OnSubtitleStyleToggled(object sender, RoutedEventArgs e)
    {
        UpdateSubtitleDependentControls();
        SaveSubtitleFromControls();
    }

    private void OnSubtitleStyleComboChanged(object sender, SelectionChangedEventArgs e) => SaveSubtitleFromControls();

    private void SaveSubtitleFromControls()
    {
        if (initializing || ViewModel is null) return;
        var text = SubtitleTextColourCombo?.SelectedItem as ComboBoxItem;
        var outline = SubtitleOutlineColourCombo?.SelectedItem as ComboBoxItem;
        var background = SubtitleBackgroundColourCombo?.SelectedItem as ComboBoxItem;
        if (text is null || outline is null || background is null || SubtitleSizeSlider is null) return;
        var style = new PlayerSettings.SubtitleStyle(
            FontSize: (int)SubtitleSizeSlider.Value,
            TextColour: (string)text.Tag,
            Outline: SubtitleOutlineToggle.IsOn,
            OutlineColour: (string)outline.Tag,
            OutlineSize: PlayerSettings.SubtitleStyle.Default.OutlineSize,
            ShadowDepth: (int)SubtitleShadowSlider.Value,
            Background: SubtitleBackgroundToggle.IsOn,
            BackgroundColour: (string)background.Tag,
            BackgroundOpacity: (int)SubtitleBackgroundOpacitySlider.Value,
            BottomMargin: (int)SubtitleBottomMarginSlider.Value,
            Padding: (int)SubtitlePaddingSlider.Value,
            CornerRadius: (int)SubtitleCornerRadiusSlider.Value,
            BlurRadius: (int)SubtitleBlurSlider.Value,
            FontFamily: (string)(SubtitleFontCombo.SelectedItem as ComboBoxItem)?.Tag ?? "");
        PlayerSettings.SaveSubtitleStyle(style);
        ViewModel.ApplySubtitleStyle();
        RefreshSubtitlePreview(style);
    }

    // Mirrors PlayerPage.ApplySubtitleOverlayStyle so the preview matches the rendered overlay.
    private void RefreshSubtitlePreview(PlayerSettings.SubtitleStyle style)
    {
        if (SubtitlePreviewText is null) return;
        const double SubtitleSizeScale = 0.4;
        SubtitlePreviewText.FontSize = style.FontSize * SubtitleSizeScale;
        SubtitlePreviewText.Foreground = new SolidColorBrush(ParseColour(style.TextColour));
        SubtitlePreviewText.FontFamily = string.IsNullOrWhiteSpace(style.FontFamily) ? new FontFamily("Segoe UI") : new FontFamily(style.FontFamily);
        SubtitlePreviewShadow.FontSize = SubtitlePreviewText.FontSize;
        SubtitlePreviewShadow.FontFamily = SubtitlePreviewText.FontFamily;
        SubtitlePreviewShadow.Foreground = new SolidColorBrush(style.Outline ? ParseColour(style.OutlineColour) : ParseColour("#000000"));
        SubtitlePreviewShadow.Opacity = style.Outline ? 1 : 0;
        SubtitlePreviewShadowOffset.X = style.Outline ? 0 : style.ShadowDepth;
        SubtitlePreviewShadowOffset.Y = style.Outline ? 0 : style.ShadowDepth;
        SubtitlePreviewBox.Padding = new Thickness(style.Padding);
        SubtitlePreviewBox.CornerRadius = new CornerRadius(style.CornerRadius);
        SubtitlePreviewBox.Background = style.Background
            ? new SolidColorBrush(ColourWithOpacity(style.BackgroundColour, style.BackgroundOpacity))
            : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        ApplyPreviewDropShadow(style);
    }

    private void ApplyPreviewDropShadow(PlayerSettings.SubtitleStyle style)
    {
        var compositor = ElementCompositionPreview.GetElementVisual(SubtitlePreviewText).Compositor;
        if (style.Outline || style.ShadowDepth <= 0)
        {
            ElementCompositionPreview.SetElementChildVisual(SubtitlePreviewText, null);
            return;
        }

        var shadow = compositor.CreateDropShadow();
        shadow.Color = ParseColour("#000000");
        shadow.Opacity = 0.8f;
        shadow.BlurRadius = (float)Math.Max(0, style.BlurRadius);
        shadow.Offset = new Vector3((float)style.ShadowDepth, (float)style.ShadowDepth, 0);
        var shadowVisual = compositor.CreateSpriteVisual();
        shadowVisual.Brush = compositor.CreateColorBrush(Microsoft.UI.Colors.Transparent);
        shadowVisual.Shadow = shadow;
        ElementCompositionPreview.SetElementChildVisual(SubtitlePreviewText, shadowVisual);
    }

    private static Windows.UI.Color ParseColour(string hex)
    {
        var value = Convert.ToUInt32(hex.TrimStart('#'), 16);
        return Windows.UI.Color.FromArgb(0xFF, (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    private static Windows.UI.Color ColourWithOpacity(string hex, int opacityPercent)
    {
        var colour = ParseColour(hex);
        return Windows.UI.Color.FromArgb((byte)Math.Round(opacityPercent / 100.0 * 255), colour.R, colour.G, colour.B);
    }

    private void OnPreservePitchToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        if (ViewModel.IsPitchPreserved != PreservePitchToggle.IsOn)
            ViewModel.TogglePreservePitchCommand.Execute(null);
    }

    private void OnSoundProfileSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || SoundProfileCombo.SelectedItem is not ComboBoxItem item) return;
        var tag = item.Tag?.ToString();
        if (!string.IsNullOrEmpty(tag))
            ViewModel.SelectSoundProfileCommand.Execute(tag);
    }
}
