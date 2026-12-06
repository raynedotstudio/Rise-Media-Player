using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Rise.App.Player;

public sealed record CustomVisualiserPreset(string Name, string FilePath, string Extension);

internal static class CustomVisualiserStore
{
    private static string? activePresetPath;

    internal static CustomVisualiserPreset? GetCachedPreset()
    {
        try
        {
            if (activePresetPath != null && File.Exists(activePresetPath))
                return ToPreset(activePresetPath);

            var dir = GetFolder();
            var existing = Directory.EnumerateFiles(dir).FirstOrDefault(IsSupportedExtension);
            if (existing != null)
            {
                activePresetPath = existing;
                return ToPreset(existing);
            }
        }
        catch { }
        return null;
    }

    internal static string? ActivePresetPath => GetCachedPreset()?.FilePath;

    private static CustomVisualiserPreset ToPreset(string path) =>
        new(Path.GetFileNameWithoutExtension(path), path, Path.GetExtension(path).ToLowerInvariant());

    internal static string GetFolder()
    {
        string baseDir;
        try
        {
            baseDir = AppStorage.Root;
        }
        catch
        {
            baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RiseMediaPlayer");
        }
        var dir = Path.Combine(baseDir, "Visualisers");
        Directory.CreateDirectory(dir);
        return dir;
    }

    internal static bool IsSupportedExtension(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".milk" or ".avs";

    internal static async Task<CustomVisualiserPreset?> PickAndCacheAsync()
    {
        var picked = await FileSelector.PickFilesAsync(new[] { ".milk", ".avs" }, multiple: false);
        if (picked.Count == 0) return null;
        var sourcePath = picked[0];

        var ext = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (ext is not (".milk" or ".avs")) return null;

        var dir = GetFolder();
        foreach (var old in Directory.EnumerateFiles(dir).Where(IsSupportedExtension).ToArray())
        {
            try { File.Delete(old); } catch { }
        }

        var dest = Path.Combine(dir, Path.GetFileName(sourcePath));
        File.Copy(sourcePath, dest, overwrite: true);
        activePresetPath = dest;
        return ToPreset(dest);
    }
}
