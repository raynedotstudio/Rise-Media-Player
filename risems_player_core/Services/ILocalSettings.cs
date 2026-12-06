using System;

namespace Rise.App.Player;

// Platform-neutral key/value store for user settings. Hosts provide the backing store.
public interface ILocalSettings
{
    bool TryGetValue(string key, out object? value);
    object? this[string key] { get; set; }
    bool Remove(string key);
}

public static class LocalSettingsStore
{
    private static ILocalSettings? current;

    public static ILocalSettings Current =>
        current ?? throw new InvalidOperationException("No local settings store has been registered. Call LocalSettingsStore.Register first.");

    public static void Register(ILocalSettings store) => current = store;
}
