using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Screenbox.Core.Helpers;

namespace Screenbox.Core.Services;

/// <summary>
/// Implements <see cref="ISettingsStorage"/> using a JSON dictionary under the app data folder.
/// </summary>
public sealed class SettingsStorage : ISettingsStorage
{
    private readonly Dictionary<string, JsonElement> _values;
    private readonly string _filePath;
    private readonly object _lock = new();

    public SettingsStorage() : this(CorePaths.SettingsFile)
    {
    }

    public SettingsStorage(string filePath)
    {
        _filePath = filePath;
        _values = Load(filePath);
    }

    public T GetValue<T>(string key, T defaultValue)
    {
        lock (_lock)
        {
            if (!_values.TryGetValue(key, out JsonElement element))
            {
                return defaultValue;
            }

            try
            {
                return element.Deserialize<T>() ?? defaultValue;
            }
            catch (JsonException)
            {
                return defaultValue;
            }
            catch (NotSupportedException)
            {
                return defaultValue;
            }
        }
    }

    public void SetValue<T>(string key, T value)
    {
        lock (_lock)
        {
            _values[key] = JsonSerializer.SerializeToElement(value);
            Save();
        }
    }

    private void Save()
    {
        try
        {
            string? directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string tempPath = _filePath + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(_values, new JsonSerializerOptions
            {
                WriteIndented = true,
            }));

            File.Move(tempPath, _filePath, overwrite: true);
        }
        catch (IOException)
        {
            // Settings are best-effort; a failed write must not crash the app.
        }
        catch (UnauthorizedAccessException)
        {
            // Settings are best-effort; a failed write must not crash the app.
        }
    }

    private static Dictionary<string, JsonElement> Load(string filePath)
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            }

            string json = File.ReadAllText(filePath);
            return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)
                   ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        }
    }
}
