using Rise.GitHub;

namespace Rise.App.Player.Extensions;

// Holds the GitHub provider loaded from an installed .risex extension. Null until one is installed and loaded.
internal static class GitHubExtensionHost
{
    internal static IGitHubProvider? Provider { get; set; }
}
