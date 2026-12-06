using System;
using System.Text.Json;
using System.Threading.Tasks;

namespace Rise.App.Player;

// Checks GitHub for a newer app release. The user is sent to the release page to download it.
public static class AppUpdateService
{
    internal const string LatestReleaseUrl = "https://api.github.com/repos/raynedotstudio/Rise-Media-Player/releases/latest";

    public sealed record AppRelease(string Version, string PageUrl);

    private static Func<Version>? currentVersion;

    // Hosts supply the running version (for example, the MSIX package version). Without a provider the update check is skipped.
    public static void SetCurrentVersionProvider(Func<Version> provider) => currentVersion = provider;

    // Returns the latest release if it is newer than the running app, otherwise null.
    // Returns null if the check fails, so the update check never affects startup.
    public static async Task<AppRelease?> FindUpdateAsync()
    {
        try
        {
            if (currentVersion is null) return null;
            using var http = new System.Net.Http.HttpClient();
            http.DefaultRequestHeaders.UserAgent.ParseAdd("RiseMediaPlayer");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using var doc = JsonDocument.Parse(await http.GetStringAsync(LatestReleaseUrl));
            var root = doc.RootElement;
            if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean()) return null;

            var tag = root.GetProperty("tag_name").GetString() ?? string.Empty;
            var pageUrl = root.GetProperty("html_url").GetString() ?? string.Empty;
            var version = tag.TrimStart('v', 'V');
            if (!Version.TryParse(version, out var latest) || string.IsNullOrEmpty(pageUrl)) return null;

            return latest > currentVersion() ? new AppRelease(version, pageUrl) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
