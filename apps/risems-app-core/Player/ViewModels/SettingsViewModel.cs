using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Rise.App.Player.Extensions;
using Rise.App.Player.Services;

namespace Rise.App.Player;

// Owns the persisted playback and personalisation preferences shown on the settings pages.
internal sealed partial class SettingsViewModel : ObservableObject
{
    public const int MaxCustomColours = 8;

    private readonly PlayerViewModel player;

    [ObservableProperty]
    private bool crossfadeEnabled;

    [ObservableProperty]
    private int crossfadeSeconds;

    [ObservableProperty]
    private bool embedExternalSubtitles;

    [ObservableProperty]
    private string audioDevice = string.Empty;

    [ObservableProperty]
    private string streamQuality = "auto";

    [ObservableProperty]
    private bool browserCookies;

    [ObservableProperty]
    private PlayerSettings.SubtitleStyle subtitleStyle = PlayerSettings.SubtitleStyle.Default;

    [ObservableProperty]
    private ElementTheme theme;

    [ObservableProperty]
    private string backdrop = "Mica";

    [ObservableProperty]
    private string visualiserColourSource = "AlbumArt";

    [ObservableProperty]
    private bool ammShowMenu;

    [ObservableProperty]
    private bool ammShowProperties;

    [ObservableProperty]
    private bool ammShowConvert;

    [ObservableProperty]
    private List<string> customVisualiserColours = [];

    public SettingsViewModel(PlayerViewModel player)
    {
        this.player = player;
        crossfadeEnabled = PlayerSettings.LoadCrossfadeEnabled();
        crossfadeSeconds = PlayerSettings.LoadCrossfadeSeconds();
        embedExternalSubtitles = PlayerSettings.LoadEmbedExternalSubtitles();
        subtitleStyle = PlayerSettings.LoadSubtitleStyle();
        theme = PlayerSettings.LoadTheme();
        backdrop = PlayerSettings.LoadNowPlayingBackdrop();
        visualiserColourSource = PlayerSettings.LoadVisualiserColourSource();
        (ammShowMenu, ammShowProperties, ammShowConvert) = PlayerSettings.LoadAmmContextMenu();
        customVisualiserColours = PlayerSettings.LoadCustomVisualiserColours();
    }

    public event Action<ElementTheme>? ThemeChanged;

    public bool IsCustomColourSource => VisualiserColourSource == "Custom";

    public bool CanAddCustomColour => CustomVisualiserColours.Count < MaxCustomColours;

    public bool CanRemoveCustomColour => CustomVisualiserColours.Count > 1;

    partial void OnCrossfadeEnabledChanged(bool value)
    {
        PlayerSettings.SaveCrossfadeEnabled(value);
        player.ApplyCrossfadeSettings();
    }

    partial void OnCrossfadeSecondsChanged(int value)
    {
        PlayerSettings.SaveCrossfadeSeconds(value);
        player.ApplyCrossfadeSettings();
    }

    partial void OnEmbedExternalSubtitlesChanged(bool value) => PlayerSettings.SaveEmbedExternalSubtitles(value);

    partial void OnAudioDeviceChanged(string value)
    {
        PlayerSettings.SaveAudioDevice(value);
        player.SetAudioDevice(value);
    }

    partial void OnStreamQualityChanged(string value) => PlayerSettings.SaveStreamQuality(value);

    partial void OnBrowserCookiesChanged(bool value) => PlayerSettings.SaveBrowserCookies(value);

    partial void OnSubtitleStyleChanged(PlayerSettings.SubtitleStyle value)
    {
        PlayerSettings.SaveSubtitleStyle(value);
        player.ApplySubtitleStyle();
    }

    partial void OnThemeChanged(ElementTheme value)
    {
        PlayerSettings.SaveTheme(value);
        ThemeChanged?.Invoke(value);
    }

    partial void OnBackdropChanged(string value)
    {
        PlayerSettings.SaveNowPlayingBackdrop(value);
        player.NotifyBackdropChanged();
    }

    partial void OnVisualiserColourSourceChanged(string value)
    {
        PlayerSettings.SaveVisualiserColourSource(value);
        OnPropertyChanged(nameof(IsCustomColourSource));
        player.RefreshVisualiserPalette();
    }

    partial void OnAmmShowMenuChanged(bool value) => SaveAmmMenu();

    partial void OnAmmShowPropertiesChanged(bool value) => SaveAmmMenu();

    partial void OnAmmShowConvertChanged(bool value) => SaveAmmMenu();

    [RelayCommand]
    private void AddCustomColour()
    {
        if (!CanAddCustomColour) return;
        var colours = new List<string>(CustomVisualiserColours) { PlayerSettings.DefaultCustomColour };
        SaveCustomColours(colours);
    }

    [RelayCommand]
    private void RemoveCustomColour(int index)
    {
        if (!CanRemoveCustomColour || index < 0 || index >= CustomVisualiserColours.Count) return;
        var colours = new List<string>(CustomVisualiserColours);
        colours.RemoveAt(index);
        SaveCustomColours(colours);
    }

    public void SetCustomColour(int index, string hex)
    {
        if (index < 0 || index >= CustomVisualiserColours.Count) return;
        var colours = new List<string>(CustomVisualiserColours);
        colours[index] = hex;
        SaveCustomColours(colours);
    }

    public string Language => PlayerSettings.LoadLanguage();

    /// <summary>Restores the appearance preferences to their defaults. The view applies the theme to its root.</summary>
    public void ResetAppearance()
    {
        Theme = ElementTheme.Default;
        Backdrop = "Acrylic";
        VisualiserColourSource = "BuiltIn";
    }

    /// <summary>Persists the chosen language and asks for a restart when it changes.</summary>
    public void SetLanguage(string tag, string displayName)
    {
        if (tag == Language) return;
        PlayerSettings.SaveLanguage(tag);
        player.RequestRestart(Strings.Format("Settings_Language_RestartBar.Title", displayName));
    }

    private void SaveAmmMenu()
    {
        PlayerSettings.SaveAmmContextMenu(AmmShowMenu, AmmShowProperties, AmmShowConvert);
        ExtensionLifecycle.RefreshShellMenuInBackground();
    }

    private void SaveCustomColours(List<string> colours)
    {
        PlayerSettings.SaveCustomVisualiserColours(colours);
        CustomVisualiserColours = colours;
        OnPropertyChanged(nameof(CanAddCustomColour));
        OnPropertyChanged(nameof(CanRemoveCustomColour));
        player.RefreshVisualiserPalette();
    }
}
