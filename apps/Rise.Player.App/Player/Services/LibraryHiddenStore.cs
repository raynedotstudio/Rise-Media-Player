using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Storage;

namespace Rise.App.Player.Services;

// Files the user has hidden from the library. They stay on disk and reappear when unhidden.
internal static class LibraryHiddenStore
{
    private const string Key = "Library.HiddenPaths";
    private const char Separator = '\n';

    internal static event EventHandler? Changed;

    internal static IReadOnlySet<string> Paths => new HashSet<string>(Load(), StringComparer.OrdinalIgnoreCase);

    internal static void Hide(IEnumerable<string> paths)
    {
        var hidden = Load().ToHashSet(StringComparer.OrdinalIgnoreCase);
        hidden.UnionWith(paths);
        Save(hidden);
    }

    internal static void Unhide(IEnumerable<string> paths)
    {
        var hidden = Load().ToHashSet(StringComparer.OrdinalIgnoreCase);
        hidden.ExceptWith(paths);
        Save(hidden);
    }

    internal static void UnhideAll() => Save(Array.Empty<string>());

    private static IReadOnlyList<string> Load()
    {
        try
        {
            return ApplicationData.Current.LocalSettings.Values[Key] is string raw
                ? raw.Split(Separator, StringSplitOptions.RemoveEmptyEntries)
                : Array.Empty<string>();
        }
        catch (Exception ex)
        {
            AppLog.Append("settings.log", $"Could not read hidden library items: {ex}");
            return Array.Empty<string>();
        }
    }

    private static void Save(IEnumerable<string> paths)
    {
        try
        {
            var ordered = paths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
            if (ordered.Length == 0) ApplicationData.Current.LocalSettings.Values.Remove(Key);
            else ApplicationData.Current.LocalSettings.Values[Key] = string.Join(Separator, ordered);
            Changed?.Invoke(null, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            AppLog.Append("settings.log", $"Could not save hidden library items: {ex}");
            throw;
        }
    }
}
