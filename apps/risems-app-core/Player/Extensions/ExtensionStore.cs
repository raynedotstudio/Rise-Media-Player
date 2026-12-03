using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Rise.Amm;
using Rise.Lyrics;
using Windows.Storage.Pickers;

namespace Rise.App.Player.Extensions;

// Installs .risex packages into %LOCALAPPDATA%\Rise Media Player\Extensions\<id>\ and loads them at startup.
internal static class ExtensionStore
{
    internal const int HostApiVersion = 1;
    internal const string LyricsExtensionId = "risems-ex-lyrics";
    internal const string AmmExtensionId = "risems-ex-amm";
    internal const string ManifestName = "manifest.json";

    private static readonly string RootFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Rise Media Player", "Extensions");

    internal static string InstallFolderFor(string id) => Path.Combine(RootFolder, id);

    // Loads the installed lyrics and AMM extensions, if any, into their host providers.
    // Folders marked for removal are deleted first, before any DLL is loaded.
    internal static void LoadInstalled()
    {
        ProcessPendingRemovals();
        CleanStaleShadowCopies();
        LyricsExtensionHost.Provider = LoadProvider<ILyricsProvider>(LyricsExtensionId);
        LyricsExtensionHost.View = LoadProvider<ILyricsView>(LyricsExtensionId);
        var ammProvider = LoadProvider<IAmmProvider>(AmmExtensionId);
        if (ammProvider != null || !Directory.Exists(InstallFolderFor(AmmExtensionId)))
            AmmExtensionHost.Provider = ammProvider;
    }

    // Returns every installed extension's manifest, in folder order.
    internal static List<ExtensionManifest> ListInstalled()
    {
        var result = new List<ExtensionManifest>();
        if (!Directory.Exists(RootFolder)) return result;
        foreach (var folder in Directory.GetDirectories(RootFolder))
        {
            if (folder.Contains(".old-", StringComparison.OrdinalIgnoreCase)) continue;
            var manifestPath = Path.Combine(folder, ManifestName);
            if (!File.Exists(manifestPath)) continue;
            try
            {
                var manifest = ReadManifest(manifestPath);
                if (manifest != null) result.Add(manifest);
            }
            catch
            {
                // Skip folders with a damaged manifest.
            }
        }
        return result;
    }

    // Each run loads from its own copy, so the install folder stays free to be replaced or removed while the app runs.
    private static readonly string ShadowRoot = Path.Combine(RootFolder, ".run", Environment.ProcessId.ToString());

    private static readonly Dictionary<string, int> loadCounts = new();

    private static void CleanStaleShadowCopies()
    {
        var runRoot = Path.Combine(RootFolder, ".run");
        if (!Directory.Exists(runRoot)) return;
        foreach (var dir in Directory.GetDirectories(runRoot))
        {
            if (string.Equals(dir, ShadowRoot, StringComparison.OrdinalIgnoreCase)) continue;
            try { Directory.Delete(dir, true); }
            catch { /* Still in use by another running instance. */ }
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
        foreach (var dir in Directory.GetDirectories(source))
            CopyDirectory(dir, Path.Combine(destination, Path.GetFileName(dir)));
    }

    private static T? LoadProvider<T>(string id) where T : class
    {
        var folder = InstallFolderFor(id);
        var manifestPath = Path.Combine(folder, ManifestName);
        if (!File.Exists(manifestPath)) return null;

        try
        {
            var manifest = ReadManifest(manifestPath);
            if (manifest == null || manifest.ApiVersion != HostApiVersion) return null;

            // Every load gets a fresh shadow folder. Loaded DLLs stay locked for the life of the process,
            // so an updated extension is loaded from new files instead of reusing the old ones.
            loadCounts.TryGetValue(id, out var count);
            loadCounts[id] = count + 1;
            var shadow = Path.Combine(ShadowRoot, $"{id}-{count}");
            CopyDirectory(folder, shadow);
            var assembly = Assembly.LoadFrom(Path.Combine(shadow, manifest.Entry));

            var type = assembly.GetTypes().FirstOrDefault(t =>
                typeof(T).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);
            return type == null ? null : (T?)Activator.CreateInstance(type);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Extension '{id}' failed to load {typeof(T).Name}: {ex}");
            return null;
        }
    }

    // Validates a .risex archive and installs it. Returns the installed manifest, or throws InvalidDataException.
    internal static ExtensionManifest Install(string risexPath)
    {
        using var archive = ZipFile.OpenRead(risexPath);
        var manifestEntry = archive.GetEntry(ManifestName)
            ?? throw new InvalidDataException("The package has no manifest.json.");

        ExtensionManifest manifest;
        using (var stream = manifestEntry.Open())
            manifest = JsonSerializer.Deserialize<ExtensionManifest>(stream)
                ?? throw new InvalidDataException("The manifest is empty.");

        ValidateManifest(manifest);

        _ = archive.GetEntry(manifest.Entry)
            ?? throw new InvalidDataException($"The package is missing {manifest.Entry}.");

        var target = InstallFolderFor(manifest.Id);
        var staging = target + ".installing";
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        Directory.CreateDirectory(staging);

        try
        {
            foreach (var item in archive.Entries)
            {
                if (item.FullName.EndsWith("/", StringComparison.Ordinal)) continue;
                var destination = Path.GetFullPath(Path.Combine(staging, item.FullName));
                if (!destination.StartsWith(Path.GetFullPath(staging) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The package contains an unsafe path.");
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                item.ExtractToFile(destination, overwrite: true);
            }

            // Old files may be locked by this process. Move the old folder aside (renames work even when
            // files inside are loaded), then put the new version in place. The old copy is removed at next start.
            if (Directory.Exists(target))
            {
                var retired = target + ".old-" + Guid.NewGuid().ToString("N");
                Directory.Move(target, retired);
                try { Directory.Delete(retired, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            Directory.Move(staging, target);
        }
        catch
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            throw;
        }

        return manifest;
    }

    // Removes an installed extension. If its DLLs are still loaded in this process, the folder is
    // marked for removal and deleted on the next start. Returns true if the extension was found.
    internal static RemoveResult Uninstall(string id)
    {
        var folder = InstallFolderFor(id);
        if (!Directory.Exists(folder)) return RemoveResult.NotFound;
        try
        {
            Directory.Delete(folder, true);
            return RemoveResult.Removed;
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        Directory.CreateDirectory(RootFolder);
        File.WriteAllText(PendingRemovalPath(id), id);
        return RemoveResult.PendingRestart;
    }

    internal enum RemoveResult { NotFound, Removed, PendingRestart }

    private static string PendingRemovalPath(string id) => Path.Combine(RootFolder, $"{id}.pending-remove");

    private static void ProcessPendingRemovals()
    {
        if (!Directory.Exists(RootFolder)) return;
        foreach (var retired in Directory.GetDirectories(RootFolder, "*.old-*"))
        {
            try { Directory.Delete(retired, true); }
            catch { /* Still locked; try again next start. */ }
        }
        foreach (var marker in Directory.GetFiles(RootFolder, "*.pending-remove"))
        {
            var id = Path.GetFileNameWithoutExtension(marker);
            try
            {
                var folder = InstallFolderFor(id);
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
                File.Delete(marker);
            }
            catch
            {
                // Leave the marker so the next start tries again.
            }
        }
    }

    // Picks a .risex file and installs it. Returns the installed manifest, or null if the user cancelled.
    internal static async Task<ExtensionManifest?> PickAndInstallAsync(IntPtr owner)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, owner);
        picker.FileTypeFilter.Add(".risex");
        var file = await picker.PickSingleFileAsync();
        if (file == null) return null;

        var manifest = Install(file.Path);
        LoadInstalled();
        return manifest;
    }

    private static void ValidateManifest(ExtensionManifest manifest)
    {
        if (string.IsNullOrWhiteSpace(manifest.Id) || manifest.Id.Any(c => !(char.IsLetterOrDigit(c) || c is '-' or '_')))
            throw new InvalidDataException("The manifest has an invalid id.");
        if (string.IsNullOrWhiteSpace(manifest.Entry) || Path.IsPathRooted(manifest.Entry) || manifest.Entry.Contains(".."))
            throw new InvalidDataException("The manifest has an invalid entry.");
        if (manifest.ApiVersion != HostApiVersion)
            throw new InvalidDataException($"This extension needs API version {manifest.ApiVersion}; this app supports {HostApiVersion}.");
    }

    private static ExtensionManifest? ReadManifest(string path)
    {
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<ExtensionManifest>(stream);
    }
}
