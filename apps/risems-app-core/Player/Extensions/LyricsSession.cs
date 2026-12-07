using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace Rise.App.Player.Extensions;

// Message bridge to the lyrics extension. The extension owns lyric loading, parsing and rendering.
internal sealed class LyricsSession
{
    private readonly LoadedExtension extension;

    internal LyricsSession(LoadedExtension extension) => this.extension = extension;

    internal Task<JsonElement?> LoadAsync(JsonObject request) =>
        extension.Invoke("lyrics.load", JsonSerializer.SerializeToElement(request));

    internal Task<JsonElement?> PlainTextAsync() =>
        extension.Invoke("lyrics.plainText", null);

    internal Task<JsonElement?> ResetSettingsAsync() =>
        extension.Invoke("lyrics.settings.reset", null);

    internal Task<JsonElement?> GetSettingsAsync() =>
        extension.Invoke("lyrics.settings.get", null);

    internal Task<JsonElement?> SetSettingsAsync(JsonObject values) =>
        extension.Invoke("lyrics.settings.set", JsonSerializer.SerializeToElement(values));
}
