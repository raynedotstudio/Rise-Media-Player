using System;
using Microsoft.UI.Xaml;

namespace Rise.App.Player;

// Windows-only theme preference. Kept apart from the shared PlayerSettings in risems_player_core.
internal static class ThemeSettings
{
    private const string KeyAppTheme = "App.Theme";

    internal static ElementTheme LoadTheme()
    {
        try
        {
            var values = LocalSettingsStore.Current;
            if (values.TryGetValue(KeyAppTheme, out var obj) && obj is string str &&
                Enum.TryParse<ElementTheme>(str, out var theme) && Enum.IsDefined(theme))
            {
                return theme;
            }
        }
        catch { }
        return ElementTheme.Default;
    }

    internal static void SaveTheme(ElementTheme theme)
    {
        try
        {
            LocalSettingsStore.Current[KeyAppTheme] = theme.ToString();
        }
        catch { }
    }
}
