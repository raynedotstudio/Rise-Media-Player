using System;
using System.Collections.Generic;
using Rise.Extensibility;

namespace Rise.App.Player.Extensions;

// Features that ship inside the player. They register through the same host as installed extensions, so the menus and
// requests keep working unchanged. Each id matches the manifest id that the installed package used.
internal static class BuiltInExtensions
{
    private static readonly (string Id, Func<IRiseExtension> Create)[] features =
    {
        ("risems-ex-amm", () => new Rise.Amm.AmmExtension()),
        ("risems-ex-lyrics", () => new Rise.Lyrics.LyricsExtension()),
        ("risems-ex-visualiser", () => new Rise.Visualiser.VisualiserExtension()),
        ("risems-ex-github", () => new Rise.GitHub.GitHubExtension()),
    };

    internal static IEnumerable<string> Ids => Array.ConvertAll(features, feature => feature.Id);

    // Creates and initialises every built-in feature, then registers it. Runs on the UI thread via ExtensionLoader.
    internal static void Register()
    {
        foreach (var (id, create) in features)
        {
            try
            {
                var host = new ExtensionHost(id);
                ExtensionLoader.InitializeOnUi(create(), host);
                var extension = new LoadedExtension(id, host);
                host.Raised += ExtensionRegistry.RaiseEvent;
                ExtensionRegistry.Set(id, extension);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Built-in feature '{id}' failed to start: {ex}");
            }
        }
    }
}
