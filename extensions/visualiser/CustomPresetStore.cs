using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Rise.Visualiser;

// Owns the single imported .milk or .avs preset. Files are copied into the extension's data folder.
internal sealed class CustomPresetStore
{
    private static readonly string[] SupportedExtensions = [".milk", ".avs"];

    private readonly string folder;
    private string? activePath;

    internal CustomPresetStore(string dataFolder)
    {
        folder = Path.Combine(dataFolder, "Visualisers");
        Directory.CreateDirectory(folder);
    }

    internal string? ActivePath
    {
        get
        {
            if (activePath != null && File.Exists(activePath)) return activePath;
            activePath = Directory.EnumerateFiles(folder).FirstOrDefault(IsSupported);
            return activePath;
        }
    }

    // Copies the source into the store, replacing any earlier preset. Returns the stored path, or null if unsupported.
    internal string? Import(string source)
    {
        if (!IsSupported(source)) return null;

        foreach (var old in Directory.EnumerateFiles(folder).Where(IsSupported).ToArray())
        {
            try { File.Delete(old); } catch (Exception ex) { Debug.WriteLine($"Could not delete old preset '{old}': {ex}"); }
        }

        var dest = Path.Combine(folder, Path.GetFileName(source));
        File.Copy(source, dest, overwrite: true);
        activePath = dest;
        return dest;
    }

    internal static bool IsSupported(string path) =>
        SupportedExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());
}
