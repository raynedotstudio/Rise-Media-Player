using System.Text.Json.Serialization;

namespace Rise.App.Player.Extensions;

// Describes a .risex package. Stored as manifest.json at the root of the archive.
public sealed class ExtensionManifest
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    [JsonPropertyName("apiVersion")] public int ApiVersion { get; set; }
    [JsonPropertyName("entry")] public string Entry { get; set; } = "";
    [JsonPropertyName("provider")] public string Provider { get; set; } = "";
}
