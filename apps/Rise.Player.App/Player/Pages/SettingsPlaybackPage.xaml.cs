using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Rise.App.Player.Extensions;
using Rise.App.Player.Services;
using Windows.ApplicationModel.DataTransfer;

namespace Rise.App.Player;

public sealed partial class SettingsPlaybackPage : UserControl
{

    private bool initializing;
    private bool crossfadeInitializing;

    public SettingsPlaybackPage()
    {
        InitializeComponent();
    }

    public PlayerViewModel ViewModel { get; set; } = null!;

    internal SettingsViewModel Settings { get; set; } = null!;

    internal IPlayerSettings Preferences { get; set; } = null!;

    internal void SyncFromState()
    {
        OpenEqualiserCard.Command = ViewModel.OpenEqualiserCommand;
        AddPluginCard.Command = ViewModel.AddMpvPluginCommand;
        OpenPluginsFolderCard.Command = ViewModel.OpenMpvPluginsFolderCommand;
        ConsoleCard.Command = ViewModel.RequestAdvancedConsoleCommand;
        ConsoleCard.IsEnabled = ViewModel.CanUseAdvanced;
        initializing = true;
        try
        {
            CrossfadeToggle.IsOn = Settings.CrossfadeEnabled;
            InitializeCrossfadeLengthCombo(Settings.CrossfadeSeconds);
            ComboBoxTagHelper.SelectByTag(SoundProfileCombo, ViewModel.SoundProfile.ToString(), selectFirstWhenMissing: true);
            EmbedExternalSubtitlesToggle.IsOn = Settings.EmbedExternalSubtitles;
            var (audioLangs, subLangs) = Preferences.PreferredTrackLanguages;
            PreferredAudioLanguagesBox.Text = audioLangs;
            PreferredSubtitleLanguagesBox.Text = subLangs;
            VolumeBoostSlider.Value = Preferences.VolumeBoostPercent;
            UpdateVolumeBoostLabel((int)VolumeBoostSlider.Value);
            ComboBoxTagHelper.SelectByTag(AutoResizeCombo, Preferences.AutoResize, selectFirstWhenMissing: true);
        }
        finally
        {
            initializing = false;
        }
        LoadLyricsSettings();
    }

    private void OnVolumeBoostChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        var percent = (int)Math.Round(e.NewValue / 25.0) * 25;
        UpdateVolumeBoostLabel(percent);
        if (initializing) return;
        Preferences.VolumeBoostPercent = percent;
        ViewModel.ApplyVolumeBoost();
    }

    private void UpdateVolumeBoostLabel(int percent) =>
        VolumeBoostLabel.Text = percent == 0 ? Strings.Get("Settings_VolumeBoost_None.Text") : $"+{percent}%";

    private void OnAutoResizeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || AutoResizeCombo.SelectedItem is not ComboBoxItem item) return;
        var tag = item.Tag?.ToString();
        if (!string.IsNullOrEmpty(tag)) Preferences.AutoResize = tag;
    }

    // Re-reads the lyrics extension state so the section greys out or enables after an install or removal.
    internal void RefreshLyricsExtensionState() => LoadLyricsSettings();

    internal void ResetFromDefaults() => _ = ResetLyricsSettingsAsync();

    // BringIntoView scrolls every enclosing ScrollViewer, including the settings page's outer one.
    internal event Action? SubtitleOptionsRequested;

    private void OnMoreSubtitleOptionsClick(object sender, RoutedEventArgs e) =>
        SubtitleOptionsRequested?.Invoke();

    internal void ScrollToSubtitles() => PlaybackSubtitlesSection.StartBringIntoView();

    private async System.Threading.Tasks.Task ResetLyricsSettingsAsync()
    {
        if (!ExtensionRegistry.Handles(LyricsSettingsRequests.Reset)) return;
        await ExtensionRegistry.InvokeFirst(LyricsSettingsRequests.Reset);
        LoadLyricsSettings();
    }

    // Values come from the lyrics extension, which stores them. Greyed out until it is installed.
    private void LoadLyricsSettings() => _ = ErrorDialog.Guard(XamlRoot, LoadLyricsSettingsAsync);

    private async Task LoadLyricsSettingsAsync()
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

    internal void ApplyComponentStates(bool equaliserInstalled) =>
        EqualiserSection.Visibility = equaliserInstalled.ToVisibility();

    internal void SetSoundProfileTag(string tag) => ComboBoxTagHelper.SelectByTag(SoundProfileCombo, tag, selectFirstWhenMissing: true);


    internal void SetInitializing(bool value) => initializing = value;





    private void InitializeCrossfadeLengthCombo(int seconds)
    {
        crossfadeInitializing = true;
        try
        {
            CrossfadeLengthCombo.Items.Clear();
            for (var s = Preferences.MinCrossfadeSeconds; s <= Preferences.MaxCrossfadeSeconds; s++)
                CrossfadeLengthCombo.Items.Add($"{s} s");
            CrossfadeLengthCombo.SelectedIndex = Math.Clamp(seconds, Preferences.MinCrossfadeSeconds, Preferences.MaxCrossfadeSeconds) - Preferences.MinCrossfadeSeconds;
        }
        finally { crossfadeInitializing = false; }
    }

    private void OnCrossfadeToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        Settings.CrossfadeEnabled = CrossfadeToggle.IsOn;
    }

    private void OnCrossfadeLengthChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || crossfadeInitializing || CrossfadeLengthCombo.SelectedIndex < 0) return;
        Settings.CrossfadeSeconds = CrossfadeLengthCombo.SelectedIndex + Preferences.MinCrossfadeSeconds;
    }




    private void OnEmbedExternalSubtitlesToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        Settings.EmbedExternalSubtitles = EmbedExternalSubtitlesToggle.IsOn;
    }

    private void OnPreferredLanguagesChanged(object sender, TextChangedEventArgs e)
    {
        if (initializing) return;
        Preferences.PreferredTrackLanguages = (PreferredAudioLanguagesBox.Text, PreferredSubtitleLanguagesBox.Text);
    }



    private void SyncAudioDeviceCombo()
    {
        var devices = ViewModel.GetAudioDevices();
        // The default entry (empty name) lets mpv choose the output device.
        var items = new List<AudioDeviceInfo> { new(string.Empty, Strings.Get("Settings_AudioDevice_Default.Text")) };
        items.AddRange(devices);
        AudioDeviceCombo.ItemsSource = items;
        var saved = Settings.AudioDevice;
        AudioDeviceCombo.SelectedItem = items.FirstOrDefault(d => d.Name == saved) ?? items[0];
    }

    private void OnAudioDeviceSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || AudioDeviceCombo.SelectedItem is not AudioDeviceInfo device) return;
        Settings.AudioDevice = device.Name;
    }

    private void OnStreamQualitySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || StreamQualityCombo.SelectedItem is not ComboBoxItem item) return;
        var tag = item.Tag?.ToString();
        if (!string.IsNullOrEmpty(tag)) Settings.StreamQuality = tag;
    }

    private void OnSoundProfileSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || SoundProfileCombo.SelectedItem is not ComboBoxItem item) return;
        var tag = item.Tag?.ToString();
        if (!string.IsNullOrEmpty(tag))
            ViewModel.SelectSoundProfileCommand.Execute(tag);
    }
}

// One now-playing bar control as shown in settings: its icon and label.
internal sealed record TransportChip(TransportControl Control, string Glyph, FontFamily Font, string Label)
{
    private static readonly FontFamily Segoe = new("Segoe Fluent Icons");

    internal static TransportChip For(TransportControl control)
    {
        var media = (FontFamily)Application.Current.Resources["MediaPlayerIcons"];
        return control switch
        {
            TransportControl.Play => new(control, "\uE768", Segoe, "Play"),
            TransportControl.SkipBack => new(control, "\uED3C", media, "Skip back"),
            TransportControl.Previous => new(control, "\uE892", Segoe, "Previous"),
            TransportControl.Next => new(control, "\uE893", Segoe, "Next"),
            TransportControl.SkipForward => new(control, "\uED3D", media, "Skip forward"),
            TransportControl.Chapters => new(control, "\uE8FD", Segoe, "Chapters"),
            TransportControl.Time => new(control, "\uE916", Segoe, "Time"),
            TransportControl.Volume => new(control, "\uE995", Segoe, "Volume"),
            TransportControl.Tracks => new(control, "\uED1E", Segoe, "Subtitles"),
            TransportControl.Lyrics => new(control, "\uF12E", Segoe, "Lyrics"),
            TransportControl.Queue => new(control, "\uE90B", Segoe, "Queue"),
            TransportControl.Fit => new(control, "\uE799", Segoe, "Zoom"),
            TransportControl.FullScreen => new(control, "\uE740", Segoe, "Full screen"),
            TransportControl.Speed => new(control, "\uEC57", Segoe, "Speed"),
            TransportControl.Share => new(control, "\uE72D", Segoe, "Share"),
            TransportControl.Cast => new(control, "\uEC15", Segoe, "Cast"),
            TransportControl.Open => new(control, "\uE8E5", Segoe, "Open"),
            TransportControl.OpenFileLocation => new(control, "\uEC50", Segoe, "Open file location"),
            TransportControl.Shuffle => new(control, "\uE8B1", Segoe, "Shuffle"),
            TransportControl.Repeat => new(control, "\uE8EE", Segoe, "Repeat"),
            _ => new(control, "\uE713", Segoe, "Settings")
        };
    }
}