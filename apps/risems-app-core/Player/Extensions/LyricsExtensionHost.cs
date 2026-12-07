using System;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace Rise.App.Player.Extensions;

// Holds the lyrics extension loaded from an installed .rmpx package. Null until one is installed and loaded.
internal static class LyricsExtensionHost
{
    internal static LyricsSession? Session { get; set; }

    // The host the lyrics extension was initialised with. Player events are published through it.
    internal static ExtensionHost? Host { get; set; }

    // Set by the player so the lyrics view can seek when a line is tapped.
    internal static Action<double>? Seek { get; set; }

    // Returns the lyric text for the current track, or empty when the extension is not loaded.
    internal static async Task<string> PlainTextAsync()
    {
        var session = Session;
        if (session == null) return "";
        var result = await session.PlainTextAsync();
        return result is { } element && element.TryGetProperty("text", out var text) ? text.GetString() ?? "" : "";
    }

    // Asks the extension to load lyrics for a track. The extension publishes the resulting state itself.
    internal static Task LoadAsync(object request) =>
        Session?.LoadAsync(JsonSerializer.SerializeToNode(request) as JsonObject ?? new JsonObject()) ?? Task.CompletedTask;
}
