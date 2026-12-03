using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace Rise.App.Player;

internal static class MpvPluginStore
{
    internal static string GetScriptsFolder()
    {
        string baseDir;
        try
        {
            baseDir = ApplicationData.Current.LocalFolder.Path;
        }
        catch
        {
            baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RiseMediaPlayer");
        }
        var dir = Path.Combine(baseDir, "mpv", "scripts");
        Directory.CreateDirectory(dir);
        return dir;
    }

    internal static IReadOnlyList<string> ListPlugins()
    {
        try
        {
            var dir = GetScriptsFolder();
            return Directory.EnumerateFiles(dir)
                .Where(IsSupportedPlugin)
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    internal static bool IsSupportedPlugin(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".lua" or ".js" or ".dll";

    internal static async Task<IReadOnlyList<string>> PickAndImportAsync(IntPtr owner)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, owner);
        picker.FileTypeFilter.Add(".lua");
        picker.FileTypeFilter.Add(".js");
        picker.FileTypeFilter.Add(".dll");
        var files = await picker.PickMultipleFilesAsync();
        if (files == null || files.Count == 0) return Array.Empty<string>();

        var dir = GetScriptsFolder();
        var imported = new List<string>();
        foreach (var file in files)
        {
            if (!IsSupportedPlugin(file.Path)) continue;
            var dest = Path.Combine(dir, Path.GetFileName(file.Path));
            File.Copy(file.Path, dest, overwrite: true);
            imported.Add(dest);
        }
        return imported;
    }

    internal static void OpenFolder()
    {
        try
        {
            var dir = GetScriptsFolder();
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        }
        catch { }
    }
}
