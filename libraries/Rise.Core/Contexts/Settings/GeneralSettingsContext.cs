using Microsoft.UI.Xaml;
using Screenbox.Core.Services;

namespace Screenbox.Core.Contexts;

/// <summary>
/// Observable state holder for general application settings.
/// </summary>
public sealed partial class GeneralSettingsContext : SettingsContextBase<GeneralSettingsContext>
{
    private const string ThemeKey = "General/Theme";
    private const string MediaPlayerPathKey = "General/MediaPlayerPath";

    public ElementTheme Theme
    {
        get => Get(ThemeKey, ElementTheme.Default);
        set => Set(ThemeKey, value);
    }

    /// <summary>
    /// Gets or sets the full path of the media player used to open files. Empty uses the system default.
    /// </summary>
    public string MediaPlayerPath
    {
        get => Get(MediaPlayerPathKey, string.Empty);
        set => Set(MediaPlayerPathKey, value);
    }

    public GeneralSettingsContext(ISettingsStorage storage) : base(storage)
    {
    }
}
