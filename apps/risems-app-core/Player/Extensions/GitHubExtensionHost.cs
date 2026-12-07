using System.Linq;

namespace Rise.App.Player.Extensions;

// Holds the loaded GitHub extension. Null until one is installed and loaded.
internal static class GitHubExtensionHost
{
    internal static LoadedExtension? Extension { get; set; }

    // Feedback menu description supplied by the extension. Null until it has been read.
    internal static string? FeedbackGlyph { get; set; }
    internal static Windows.System.VirtualKey? FeedbackKey { get; set; }
    internal static bool FeedbackCtrl { get; set; }
    internal static bool FeedbackShift { get; set; }

    // Shortcut text shown in the menu, for example "Ctrl+G". Null when the extension gives no key.
    internal static string? FeedbackShortcut =>
        FeedbackKey is { } key
            ? string.Join("+", new[] { FeedbackCtrl ? "Ctrl" : null, FeedbackShift ? "Shift" : null, key.ToString() }
                .Where(part => part != null))
            : null;
}
