using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Rise.App.Player;

namespace Rise.App.Services;

// Desktop settings store that persists to a JSON file in the user's local app data folder.
internal sealed class JsonFileSettings : ILocalSettings
{
    private readonly object gate = new();
    private readonly string path;
    private readonly Dictionary<string, object?> values;

    public JsonFileSettings()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RiseMediaPlayer");
        Directory.CreateDirectory(folder);
        path = Path.Combine(folder, "settings.json");
        values = Load(path);
    }

    public bool TryGetValue(string key, out object? value)
    {
        lock (gate) return values.TryGetValue(key, out value);
    }

    public object? this[string key]
    {
        get { lock (gate) return values.TryGetValue(key, out var v) ? v : null; }
        set { lock (gate) { values[key] = value; Save(); } }
    }

    public bool Remove(string key)
    {
        lock (gate)
        {
            var removed = values.Remove(key);
            if (removed) Save();
            return removed;
        }
    }

    private static Dictionary<string, object?> Load(string file)
    {
        var result = new Dictionary<string, object?>();
        if (!File.Exists(file)) return result;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                result[prop.Name] = prop.Value.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.String => prop.Value.GetString(),
                    JsonValueKind.Number when prop.Value.TryGetInt32(out var i) => i,
                    JsonValueKind.Number => prop.Value.GetDouble(),
                    _ => null,
                };
            }
        }
        catch (JsonException)
        {
            // A corrupt settings file should not stop the app; start with defaults.
        }
        return result;
    }

    private void Save()
    {
        var dict = new Dictionary<string, object?>(values);
        File.WriteAllText(path, JsonSerializer.Serialize(dict));
    }
}
