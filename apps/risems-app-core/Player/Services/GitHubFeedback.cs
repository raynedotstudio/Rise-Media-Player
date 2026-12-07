using System;
using System.Text.Json;
using System.Threading.Tasks;
using Rise.App.Player.Extensions;

namespace Rise.App.Player.Services;

// Feedback menu item and shortcut described by the GitHub extension. Entry points are only shown when Available is true.
internal static class GitHubFeedback
{
    // Available only when the GitHub extension is loaded and supplies a feedback menu.
    internal static bool Available => GitHubExtensionHost.Extension != null;

    // True when the key press matches the shortcut the GitHub extension declares for its feedback item.
    internal static bool MatchesShortcut(Windows.System.VirtualKey key, bool ctrl, bool shift) =>
        Available && GitHubExtensionHost.FeedbackKey is { } shortcutKey
        && key == shortcutKey && ctrl == GitHubExtensionHost.FeedbackCtrl && shift == GitHubExtensionHost.FeedbackShift;

    internal static async Task OpenAsync()
    {
        var extension = GitHubExtensionHost.Extension;
        if (extension == null) return;

        var response = await extension.Invoke("github.feedbackUri", null);
        if (response is not { ValueKind: JsonValueKind.String } element) return;
        if (!Uri.TryCreate(element.GetString(), UriKind.Absolute, out var uri)) return;
        await Windows.System.Launcher.LaunchUriAsync(uri);
    }
}
