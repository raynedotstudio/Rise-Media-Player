using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rise.Lyrics;

// Lyric preferences the extension owns. Stored as JSON in the extension's data folder.
internal sealed class LyricsSettings
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public bool InternetFallback { get; set; } = true;
    public bool Unison { get; set; } = true;
    public bool Lrclib { get; set; } = true;
    public bool Embed { get; set; }

    [JsonIgnore]
    public string FilePath { get; private set; } = "";

    public static LyricsSettings Load(string dataFolder)
    {
        var path = Path.Combine(dataFolder, "settings.json");
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<LyricsSettings>(File.ReadAllText(path)) is { } saved)
            {
                saved.FilePath = path;
                return saved;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            System.Diagnostics.Debug.WriteLine($"Lyrics settings could not be read: {ex.Message}");
        }
        return new LyricsSettings { FilePath = path };
    }

    public void Save()
    {
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Options));
    }

    public void ResetToDefaults()
    {
        InternetFallback = true;
        Unison = true;
        Lrclib = true;
        Embed = false;
    }
}
