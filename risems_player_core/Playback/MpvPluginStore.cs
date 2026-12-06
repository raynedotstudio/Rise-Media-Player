using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace Rise.App.Player;

internal static class MpvPluginStore
{
    internal static string GetScriptsFolder()
    {
        string? baseDir = null;
        try
        {
            baseDir = AppStorage.Root;
        }
        catch
        {
        }
        return MpvPluginFolder.GetScriptsFolder(baseDir);
    }

    internal static IReadOnlyList<string> ListPlugins() => MpvPluginFolder.ListPlugins(GetScriptsFolderBaseOrNull());

    private static string? GetScriptsFolderBaseOrNull()
    {
        try { return AppStorage.Root; }
        catch { return null; }
    }

    internal static bool IsSupportedPlugin(string path) => MpvPluginFolder.IsSupportedPlugin(path);

    internal static async Task<IReadOnlyList<string>> PickAndImportAsync()
    {
        var files = await FileSelector.PickFilesAsync(new[] { ".lua", ".js", ".dll" }, multiple: true);
        if (files.Count == 0) return Array.Empty<string>();

        var dir = GetScriptsFolder();
        var imported = new List<string>();
        foreach (var source in files)
        {
            if (!IsSupportedPlugin(source)) continue;
            var dest = Path.Combine(dir, Path.GetFileName(source));
            File.Copy(source, dest, overwrite: true);
            imported.Add(dest);
        }
        return imported;
    }
}
