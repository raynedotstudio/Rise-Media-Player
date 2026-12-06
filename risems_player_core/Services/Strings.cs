using System;

namespace Rise.App.Player;

// Resolves UI text by key. Hosts register a provider backed by their resource store.
public static class Strings
{
    private static Func<string, string?> provider = key => null;

    public static void SetProvider(Func<string, string?> lookup) => provider = lookup ?? (key => null);

    public static string Get(string key)
    {
        var resourceId = key.Replace('.', '/');
        var value = provider(resourceId);
        return string.IsNullOrEmpty(value) ? resourceId : value;
    }

    public static string Format(string key, params object[] args) => string.Format(Get(key), args);
}
