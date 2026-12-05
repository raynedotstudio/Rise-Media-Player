using System;
using System.Threading.Tasks;
using Rise.App.Player.Extensions;

namespace Rise.App.Player.Services;

// Feedback actions provided by the GitHub extension. Entry points are only shown when Available is true.
internal static class GitHubFeedback
{
    // Available only when the GitHub extension supplies a feedback address.
    internal static bool Available => GitHubExtensionHost.Provider?.FeedbackUri != null;

    internal static async Task OpenAsync()
    {
        var uri = GitHubExtensionHost.Provider?.FeedbackUri;
        if (uri != null) await Windows.System.Launcher.LaunchUriAsync(uri);
    }
}
