using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Rise.App.Player.Services;
using Windows.Storage.Pickers;

namespace Rise.App.Player.Extensions;

// Installs .rmpx packages into %LOCALAPPDATA%\Rise Media Player\Extensions\<id>\ and loads them at startup.
internal static class ExtensionStore
{
    internal const int HostApiVersion = 2;
    internal const string LyricsExtensionId = "risems-ex-lyrics";
    internal const string VisualiserExtensionId = "risems-ex-visualiser";
    internal const string AmmExtensionId = "risems-ex-amm";
    internal const string GitHubExtensionId = "risems-ex-github";
    internal const string ManifestName = "manifest.json";
    internal const string BundledFolderName = "BundledExtensions";

    private static readonly string RootFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Rise Media Player", "Extensions");

    internal static string InstallFolderFor(string id) => Path.Combine(RootFolder, id);

    // Installs the bundled .rmpx packages that are missing or older than the shipped version.
    // An extension the user removed stays removed until a newer version ships or the user installs it again.
    internal static void InstallBundled()
    {
        var bundledFolder = Path.Combine(AppContext.BaseDirectory, BundledFolderName);
        if (!Directory.Exists(bundledFolder)) return;

        var installed = ListInstalled().ToDictionary(m => m.Id, m => m.Version, StringComparer.OrdinalIgnoreCase);
        foreach (var package in Directory.GetFiles(bundledFolder, "*.rmpx"))
        {
            try
            {
                var bundled = ReadLocalPackage(package);
                if (bundled == null) continue;
                if (installed.TryGetValue(bundled.Id, out var currentVersion)
                    && !IsNewerVersion(bundled.Version, currentVersion)) continue;
                if (File.Exists(RemovedMarkerPath(bundled.Id))
                    && !IsNewerVersion(bundled.Version, File.ReadAllText(RemovedMarkerPath(bundled.Id)).Trim())) continue;
                Install(package);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Bundled extension '{package}' failed to install: {ex}");
            }
        }
    }

    // Runs before the window exists: removes folders marked for removal and loads the AMM provider,
    // which a cold start from Explorer needs to handle AMM launches.
    internal static void LoadInstalled()
    {
        ProcessPendingRemovals();
        CleanStaleShadowCopies();
        AmmExtensionHost.Loaded = LoadExtension(AmmExtensionId);
        AmmExtensionHost.PropertiesGlyph = null;
        AmmExtensionHost.PropertiesKey = null;
        AmmExtensionHost.PropertiesCtrl = false;
        AmmExtensionHost.PropertiesShift = false;
        if (AmmExtensionHost.Loaded != null)
        {
            AmmHostServices.Register(payload => AmmExtensionHost.SaveMediaTags?.Invoke(payload) ?? Task.FromResult<JsonElement?>(null));
            _ = ReadPropertiesMenuAsync(AmmExtensionHost.Loaded);
        }
    }

    // Reads the Properties menu description the AMM extension supplies. Menus fall back to no shortcut until it arrives.
    private static async Task ReadPropertiesMenuAsync(LoadedExtension extension)
    {
        var response = await extension.Invoke("amm.menu", null);
        if (response is not { ValueKind: JsonValueKind.Object } menu) return;
        if (menu.TryGetProperty("glyph", out var glyph) && glyph.ValueKind == JsonValueKind.String)
            AmmExtensionHost.PropertiesGlyph = glyph.GetString();
        if (menu.TryGetProperty("key", out var key) && key.ValueKind == JsonValueKind.String
            && Enum.TryParse<Windows.System.VirtualKey>(key.GetString(), true, out var virtualKey))
            AmmExtensionHost.PropertiesKey = virtualKey;
        AmmExtensionHost.PropertiesCtrl = menu.TryGetProperty("ctrl", out var ctrl) && ctrl.ValueKind == JsonValueKind.True;
        AmmExtensionHost.PropertiesShift = menu.TryGetProperty("shift", out var shift) && shift.ValueKind == JsonValueKind.True;
    }

    // Loads the lyrics provider and view. Call after the window is shown, off the UI thread,
    // and never concurrently with LoadInstalled, because LoadExtension updates shared shadow-copy state.
    internal static void LoadLyricsInstalled()
    {
        var extension = LoadExtension(LyricsExtensionId);
        LyricsExtensionHost.Session = extension == null ? null : new LyricsSession(extension);
        LyricsExtensionHost.Host = extension?.Host;
        if (extension?.Host is { } host)
        {
            host.Raised += (name, payload) =>
            {
                if (name != "player.seek" || payload is not { ValueKind: System.Text.Json.JsonValueKind.Object } p) return;
                if (p.TryGetProperty("positionMs", out var ms) && ms.TryGetDouble(out var positionMs))
                    LyricsExtensionHost.Seek?.Invoke(positionMs);
            };
        }
    }

    // Loads the visualiser renderer. Null until the visualiser extension is installed.
    internal static void LoadVisualiserInstalled()
    {
        var extension = LoadExtension(VisualiserExtensionId);
        VisualiserExtensionHost.Renderer = extension == null ? null : new VisualiserSession(extension);
        if (extension != null)
            ExtensionHost.Services["host.pickVisualiserPreset"] = _ => PickVisualiserPresetAsync();
    }

    // Shows the file picker for a visualiser preset. Returns the chosen path, or null if cancelled.
    private static async Task<JsonElement?> PickVisualiserPresetAsync()
    {
        var picker = WindowPickers.FileOpen(App.CurrentWindowHandle, Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary);
        picker.FileTypeFilter.Add(".milk");
        picker.FileTypeFilter.Add(".avs");
        var picked = await picker.PickSingleFileAsync();
        return picked == null ? null : JsonSerializer.SerializeToElement(picked.Path);
    }

    // Loads the GitHub extension. Null until the GitHub extension is installed.
    internal static void LoadGitHubInstalled()
    {
        GitHubExtensionHost.Extension = LoadExtension(GitHubExtensionId);
        GitHubExtensionHost.FeedbackGlyph = null;
        GitHubExtensionHost.FeedbackKey = null;
        GitHubExtensionHost.FeedbackCtrl = false;
        GitHubExtensionHost.FeedbackShift = false;
        if (GitHubExtensionHost.Extension != null) _ = ReadFeedbackMenuAsync(GitHubExtensionHost.Extension);
    }

    // Reads the feedback menu description the GitHub extension supplies. Menus fall back to no shortcut until it arrives.
    private static async Task ReadFeedbackMenuAsync(LoadedExtension extension)
    {
        var response = await extension.Invoke("github.feedbackMenu", null);
        if (response is not { ValueKind: JsonValueKind.Object } menu) return;
        if (menu.TryGetProperty("glyph", out var glyph) && glyph.ValueKind == JsonValueKind.String)
            GitHubExtensionHost.FeedbackGlyph = glyph.GetString();
        if (menu.TryGetProperty("key", out var key) && key.ValueKind == JsonValueKind.String
            && Enum.TryParse<Windows.System.VirtualKey>(key.GetString(), true, out var virtualKey))
            GitHubExtensionHost.FeedbackKey = virtualKey;
        GitHubExtensionHost.FeedbackCtrl = menu.TryGetProperty("ctrl", out var ctrl) && ctrl.ValueKind == JsonValueKind.True;
        GitHubExtensionHost.FeedbackShift = menu.TryGetProperty("shift", out var shift) && shift.ValueKind == JsonValueKind.True;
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
    private static readonly string ShadowRoot = Path.Combine(RootFolder, ".run", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));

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

    // Loads an installed extension through its [RiseExtension] entry type. Null when it is missing or incompatible.
    internal static LoadedExtension? LoadExtension(string id)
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
            return ExtensionLoader.Load(id, shadow, manifest.Entry);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Extension '{id}' failed to load: {ex}");
            return null;
        }
    }

    // Validates a .rmpx archive and installs it. Returns the installed manifest, or throws InvalidDataException.
    internal static ExtensionManifest Install(string packagePath)
    {
        using var archive = ZipFile.OpenRead(packagePath);
        var manifestEntry = archive.GetEntry(ManifestName)
            ?? throw new InvalidDataException("The package isn't a valid .rmpx extension.");

        ExtensionManifest manifest;
        using (var stream = manifestEntry.Open())
            manifest = JsonSerializer.Deserialize<ExtensionManifest>(stream)
                ?? throw new InvalidDataException("The manifest is empty.");

        ValidateManifest(manifest);
        // Verify before anything is extracted: unsigned or tampered packages never reach the disk.
        ExtensionSignature.Verify(archive);

        _ = archive.GetEntry(manifest.Entry)
            ?? throw new InvalidDataException($"The package is missing {manifest.Entry}.");

        var target = InstallFolderFor(manifest.Id);
        if (File.Exists(RemovedMarkerPath(manifest.Id))) File.Delete(RemovedMarkerPath(manifest.Id));
        var staging = target + ".installing";
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        Directory.CreateDirectory(staging);

        try
        {
            foreach (var item in archive.Entries)
            {
                if (item.FullName.EndsWith('/')) continue;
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

        // Record the removed version so bundled packages of the same or older version are not reinstalled.
        var version = ReadManifest(Path.Combine(folder, ManifestName))?.Version ?? string.Empty;
        try
        {
            Directory.CreateDirectory(RootFolder);
            File.WriteAllText(RemovedMarkerPath(id), version);
        }
        catch (IOException)
        {
            // A missing marker only means a bundled copy may be reinstalled; removal itself must still proceed.
        }
        catch (UnauthorizedAccessException)
        {
        }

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

    private static string RemovedMarkerPath(string id) => Path.Combine(RootFolder, $"{id}.removed");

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

    internal const string CatalogReleasesUrl = "https://api.github.com/repos/raynedotstudio/risems-core-extensions/releases";

    // Returns the newest .rmpx asset for each extension across the catalogue's releases (newest release first).
    // Returns an empty list if there are no releases or the API is unreachable.
    internal static async Task<List<CatalogEntry>> FetchCatalogAsync()
    {
        var result = new List<CatalogEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var http = new System.Net.Http.HttpClient();
            http.DefaultRequestHeaders.UserAgent.ParseAdd("RiseMediaPlayer");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using var listing = await http.GetAsync(CatalogReleasesUrl);
            if (!listing.IsSuccessStatusCode) return result;
            using var doc = JsonDocument.Parse(await listing.Content.ReadAsStringAsync());
            foreach (var release in doc.RootElement.EnumerateArray())
            {
                if (release.GetProperty("draft").GetBoolean()) continue;
                foreach (var asset in release.GetProperty("assets").EnumerateArray())
                {
                    var name = asset.GetProperty("name").GetString() ?? "";
                    if (!name.EndsWith(".rmpx", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!seen.Add(name)) continue;
                    var url = asset.GetProperty("browser_download_url").GetString();
                    if (url == null) continue;
                    var info = await ReadCatalogManifestAsync(http, url, name);
                    if (info == null) continue;
                    result.Add(new CatalogEntry(name, url, info.Id, info.Name, info.Version, info.Glyph));
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Catalogue lookup failed: {ex.Message}");
        }
        return result;
    }

    // Returns the catalogue packages that are newer than the installed copy of the same extension.
    internal static async Task<List<CatalogEntry>> FindUpdatesAsync()
    {
        var installed = ListInstalled().ToDictionary(m => m.Id, m => m.Version, StringComparer.OrdinalIgnoreCase);
        var updates = new List<CatalogEntry>();
        foreach (var entry in await FetchCatalogAsync())
        {
            if (installed.TryGetValue(entry.Id, out var currentVersion) && IsNewerVersion(entry.Version, currentVersion))
                updates.Add(entry);
        }
        return updates;
    }

    private static readonly Dictionary<string, CatalogManifestInfo> CatalogManifestCache = new(StringComparer.OrdinalIgnoreCase);

    internal sealed record CatalogManifestInfo(string Id, string Name, string Version, string? Glyph);

    // Reads id, name and version from a package's manifest.json. Results are cached per download URL, so each
    // package is downloaded once per session. Returns null if the manifest can't be read, so the package is skipped.
    private static async Task<CatalogManifestInfo?> ReadCatalogManifestAsync(System.Net.Http.HttpClient http, string url, string fileName)
    {
        if (CatalogManifestCache.TryGetValue(url, out var cached)) return cached;

        var temp = Path.Combine(Path.GetTempPath(), $"risems-probe-{Guid.NewGuid():N}.rmpx");
        try
        {
            using (var response = await http.GetAsync(url))
            {
                if (!response.IsSuccessStatusCode) return null;
                await File.WriteAllBytesAsync(temp, await response.Content.ReadAsByteArrayAsync());
            }
            using var archive = ZipFile.OpenRead(temp);
            var entry = archive.GetEntry(ManifestName);
            if (entry == null) return null;
            using var stream = entry.Open();
            var manifest = JsonSerializer.Deserialize<ExtensionManifest>(stream);
            if (manifest == null || string.IsNullOrWhiteSpace(manifest.Id)) return null;
            var info = new CatalogManifestInfo(manifest.Id, string.IsNullOrWhiteSpace(manifest.Name) ? manifest.Id : manifest.Name, manifest.Version, manifest.Glyph);
            CatalogManifestCache[url] = info;
            return info;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Could not read manifest for {fileName}: {ex.Message}");
            return null;
        }
        finally
        {
            try { File.Delete(temp); } catch { /* Temp file; the OS cleans it up. */ }
        }
    }

    // True when the catalogue version is newer than the installed one. Unparseable versions compare as strings.
    internal static bool IsNewerVersion(string candidate, string installed)
    {
        if (Version.TryParse(candidate, out var c) && Version.TryParse(installed, out var i)) return c > i;
        return string.Compare(candidate, installed, StringComparison.OrdinalIgnoreCase) > 0;
    }

    // Downloads a catalogue package to a temp file and installs it. Returns the installed manifest.
    internal static async Task<ExtensionManifest> InstallFromCatalogAsync(CatalogEntry entry)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"risems-{Guid.NewGuid():N}.rmpx");
        try
        {
            using var http = new System.Net.Http.HttpClient();
            using (var response = await http.GetAsync(entry.DownloadUrl))
            {
                response.EnsureSuccessStatusCode();
                await File.WriteAllBytesAsync(temp, await response.Content.ReadAsByteArrayAsync());
            }
            var manifest = Install(temp);
            LoadInstalled();
            return manifest;
        }
        finally
        {
            try { File.Delete(temp); } catch { /* Temp file; the OS cleans it up. */ }
        }
    }

    // Lets the user pick a .rmpx file. Returns its path, or null if the user cancelled.
    internal static async Task<string?> PickPackageAsync(IntPtr owner)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, owner);
        picker.FileTypeFilter.Add(".rmpx");
        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    // Reads name and version from a local package so the user can confirm before installing. Returns null if unreadable.
    internal static ExtensionManifest? ReadLocalPackage(string path)
    {
        try
        {
            using var archive = ZipFile.OpenRead(path);
            var entry = archive.GetEntry(ManifestName);
            if (entry == null) return null;
            using var stream = entry.Open();
            var manifest = JsonSerializer.Deserialize<ExtensionManifest>(stream);
            return manifest == null || string.IsNullOrWhiteSpace(manifest.Id) ? null : manifest;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Could not read package {path}: {ex.Message}");
            return null;
        }
    }

    // Installs a local .rmpx file after the caller has confirmed it.
    internal static ExtensionManifest InstallLocalPackage(string path)
    {
        var manifest = Install(path);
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
