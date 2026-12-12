using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rise.ContentHub;

// One sidebar entry. Pages are shown in the hub; actions run a player service; settings opens the hub settings page.
public sealed class SidebarItem
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    // Localised text for Label, filled in when the window loads. Not saved.
    [JsonIgnore] public string Title { get; set; } = "";
    [JsonPropertyName("glyph")] public string Glyph { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "page";
    [JsonPropertyName("service")] public string? Service { get; set; }
    [JsonPropertyName("pinned")] public bool Pinned { get; set; } = true;
    [JsonPropertyName("footer")] public bool Footer { get; set; }
}

public sealed class SidebarDocument
{
    [JsonPropertyName("items")] public List<SidebarItem> Items { get; set; } = new();
}

// Loads and saves the sidebar layout as JSON in the extension's data folder.
// The default layout is embedded in the assembly and is used when no saved file exists or the saved file cannot be read.
public static class SidebarConfig
{
    private const string DefaultResource = "RiseContentHub.Sidebar.default-sidebar.json";
    private const string FileName = "sidebar.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static SidebarDocument Load(string dataFolder)
    {
        var path = Path.Combine(dataFolder, FileName);
        try
        {
            if (File.Exists(path))
            {
                var saved = JsonSerializer.Deserialize<SidebarDocument>(File.ReadAllText(path), Options);
                if (saved is { Items.Count: > 0 }) return Merge(saved);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            System.Diagnostics.Debug.WriteLine($"Sidebar layout unreadable, using defaults: {ex.Message}");
        }
        return Defaults();
    }

    public static void Save(string dataFolder, SidebarDocument document)
    {
        File.WriteAllText(Path.Combine(dataFolder, FileName), JsonSerializer.Serialize(document, Options));
    }

    public static SidebarDocument Defaults()
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream(DefaultResource)
            ?? throw new InvalidOperationException($"Missing embedded resource '{DefaultResource}'.");
        return JsonSerializer.Deserialize<SidebarDocument>(stream, Options) ?? new SidebarDocument();
    }

    // Keeps saved order and state, and adds any default entries a saved file does not contain, so new built-in items appear after an update.
    private static SidebarDocument Merge(SidebarDocument saved)
    {
        var known = new HashSet<string>(saved.Items.Select(item => item.Id), StringComparer.Ordinal);
        foreach (var item in Defaults().Items.Where(item => !known.Contains(item.Id)))
            saved.Items.Add(item);
        return saved;
    }
}
