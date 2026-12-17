using System;
using System.Text.Json;
using System.Threading.Tasks;
using Windows.ApplicationModel;

namespace Rise.App.Player.Services;

// Checks GitHub for a newer app release. The user is sent to the release page to download it.
internal static class AppUpdateService
{
    internal const string LatestReleaseUrl = "https://api.github.com/repos/raynedotstudio/Rise-Media-Player/releases/latest";

    internal sealed record AppRelease(string Version, string PageUrl);

    // Returns the latest release if it is newer than the running app, otherwise null.
    // Returns null if the check fails, so the update check never affects startup.
    internal static async Task<AppRelease?> FindUpdateAsync()
    {
        if (!NetworkStatus.HasInternetAccess()) return null;
        try
        {
            using var request = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, LatestReleaseUrl);
            request.Headers.UserAgent.ParseAdd("RiseMediaPlayer");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await StreamingHttp.Shared.SendAsync(request);
            if (!response.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean()) return null;

            var tag = root.GetProperty("tag_name").GetString() ?? string.Empty;
            var pageUrl = root.GetProperty("html_url").GetString() ?? string.Empty;
            var version = tag.TrimStart('v', 'V');
            if (!Version.TryParse(version, out var latest) || string.IsNullOrEmpty(pageUrl)) return null;

            return latest > CurrentVersion() ? new AppRelease(version, pageUrl) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // Reads the installed MSIX version. Throws if the app isn't packaged, which the caller treats as "no update check".
    private static Version CurrentVersion()
    {
        var v = Package.Current.Id.Version;
        return new Version(v.Major, v.Minor, v.Build, v.Revision);
    }
}
