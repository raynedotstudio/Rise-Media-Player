using Windows.Storage;

namespace Rise.App.Player;

// WinUI host adapter that backs the shared settings store with ApplicationData.
internal sealed class ApplicationDataSettings : ILocalSettings
{
    public bool TryGetValue(string key, out object? value)
    {
        value = ApplicationData.Current.LocalSettings.Values[key];
        return value is not null;
    }

    public object? this[string key]
    {
        get => ApplicationData.Current.LocalSettings.Values[key];
        set => ApplicationData.Current.LocalSettings.Values[key] = value;
    }

    public bool Remove(string key) => ApplicationData.Current.LocalSettings.Values.Remove(key);
}
