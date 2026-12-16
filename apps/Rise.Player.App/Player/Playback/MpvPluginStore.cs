using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Rise.App.Player.Services;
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
                .Where(IsValidPlugin)
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    // mpv's load-script accepts Lua and JavaScript scripts, and native plugins that export mpv_open_cplugin.
    internal static bool IsValidPlugin(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".lua" or ".js" => LooksLikeTextScript(path),
        ".dll" => HasNativeEntryPoint(path, PeMagic),
        ".so" => HasNativeEntryPoint(path, ElfMagic),
        ".dylib" => HasNativeEntryPoint(path, MachOMagics),
        _ => false
    };

    // Rejects binary content in a script, since a renamed binary is not a script mpv can load.
    internal static bool LooksLikeTextScript(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var buffer = new byte[4096];
            var read = stream.Read(buffer, 0, buffer.Length);
            return Array.IndexOf(buffer, (byte)0, 0, read) < 0;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static readonly byte[] PeMagic = { 0x4D, 0x5A };
    private static readonly byte[] ElfMagic = { 0x7F, 0x45, 0x4C, 0x46 };
    private static readonly byte[][] MachOMagics =
    {
        new byte[] { 0xFE, 0xED, 0xFA, 0xCE },
        new byte[] { 0xFE, 0xED, 0xFA, 0xCF },
        new byte[] { 0xCE, 0xFA, 0xED, 0xFE },
        new byte[] { 0xCF, 0xFA, 0xED, 0xFE },
        new byte[] { 0xCA, 0xFE, 0xBA, 0xBE }
    };

    // Confirms the file is a native binary of the expected format and that it exports mpv_open_cplugin.
    // The file is only read as bytes; the library is never loaded, so nothing in it runs.
    private static bool HasNativeEntryPoint(string path, params byte[][] magics)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            if (!magics.Any(magic => StartsWith(bytes, magic))) return false;
            return ContainsAscii(bytes, MpvEntryPoint);
        }
        catch (IOException)
        {
            return false;
        }
    }

    private const string MpvEntryPoint = "mpv_open_cplugin";

    private static bool StartsWith(byte[] bytes, byte[] prefix) =>
        bytes.Length >= prefix.Length && bytes.AsSpan(0, prefix.Length).SequenceEqual(prefix);

    // Symbol names sit in a string table, so the entry point must be a whole NUL-delimited string.
    private static bool ContainsAscii(byte[] bytes, string text)
    {
        var needle = new byte[text.Length + 2];
        System.Text.Encoding.ASCII.GetBytes(text, 0, text.Length, needle, 1);
        return bytes.AsSpan().IndexOf(needle) >= 0;
    }

    internal sealed record ImportResult(IReadOnlyList<string> Imported, IReadOnlyList<string> Rejected);

    internal static async Task<ImportResult> PickAndImportAsync(IFilePicker picker)
    {
        var files = await picker.PickMultipleFilesAsync(new[] { ".lua", ".js", ".so", ".dll", ".dylib" });
        if (files.Count == 0) return new ImportResult(Array.Empty<string>(), Array.Empty<string>());

        var dir = GetScriptsFolder();
        var imported = new List<string>();
        var rejected = new List<string>();
        foreach (var file in files)
        {
            if (!IsValidPlugin(file))
            {
                rejected.Add(Path.GetFileName(file));
                continue;
            }
            var dest = Path.Combine(dir, Path.GetFileName(file));
            File.Copy(file, dest, overwrite: true);
            imported.Add(dest);
        }
        return new ImportResult(imported, rejected);
    }

    // Removes a plugin from the scripts folder. The running mpv keeps it loaded until the next start.
    internal static void Delete(string path) => File.Delete(path);

    internal static void OpenFolder()
    {
        try
        {
            ShellLauncher.OpenFolderInExplorer(GetScriptsFolder());
        }
        catch (Exception ex) { _ = ErrorDialog.ShowAsync(null, ex); }
    }
}
