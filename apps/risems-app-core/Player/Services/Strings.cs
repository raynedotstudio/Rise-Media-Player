using Microsoft.Windows.ApplicationModel.Resources;

namespace Rise.App.Player.Services;

internal static class Strings
{
    private static readonly ResourceLoader Loader = new();

    public static string Get(string key)
    {
        var resourceId = key.Replace('.', '/');
        var value = Loader.GetString(resourceId);
        return string.IsNullOrEmpty(value) ? resourceId : value;
    }

    public static string Format(string key, params object[] args) => string.Format(Get(key), args);
}
