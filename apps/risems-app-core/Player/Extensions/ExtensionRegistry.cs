using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace Rise.App.Player.Extensions;

// The loaded extensions, keyed by extension id. The player talks to extensions only through this registry and the generic
// Invoke and Publish calls. It holds no typed extension state.
internal static class ExtensionRegistry
{
    internal const string OpenPropertiesRequest = "amm.openForPath";
    internal const string FeedbackUriRequest = "github.feedbackUri";
    internal const string FeedbackMenuRequest = "github.feedbackMenu";
    internal const string SaveRequest = "amm.saveRequest";

    private static readonly Dictionary<string, LoadedExtension> loaded = new(System.StringComparer.Ordinal);

    internal static void Set(string extensionId, LoadedExtension? extension)
    {
        if (extension == null) loaded.Remove(extensionId);
        else loaded[extensionId] = extension;
    }

    internal static bool IsLoaded(string extensionId) => loaded.ContainsKey(extensionId);

    // The host of a loaded extension, used to attach its views. Null when the extension is not loaded.
    internal static ExtensionHost? HostOf(string extensionId) =>
        loaded.TryGetValue(extensionId, out var extension) ? extension.Host : null;

    // Raised when any loaded extension raises an event for the player (for example a seek request). The player subscribes once.
    internal static event System.Action<string, JsonElement?>? EventRaised;

    internal static void RaiseEvent(string eventName, JsonElement? payload) => EventRaised?.Invoke(eventName, payload);

    // Calls a request on a loaded extension. Returns null when the extension is not loaded or does not handle the request.
    internal static Task<JsonElement?> Invoke(string extensionId, string request, JsonElement? payload = null) =>
        loaded.TryGetValue(extensionId, out var extension)
            ? extension.Invoke(request, payload)
            : Task.FromResult<JsonElement?>(null);

    // Calls a request on the first loaded extension that handles it. Returns null when none does.
    internal static async Task<JsonElement?> InvokeFirst(string request, JsonElement? payload = null)
    {
        foreach (var extension in loaded.Values.ToArray())
        {
            var result = await extension.Invoke(request, payload);
            if (result != null) return result;
        }
        return null;
    }

    // True when at least one loaded extension handles the request.
    internal static bool Handles(string request) => loaded.Values.Any(extension => extension.Host.Handles(request));

    internal static bool CanOpenProperties => Handles(OpenPropertiesRequest);

    internal static Task<JsonElement?> OpenPropertiesForPathAsync(string path) =>
        InvokeFirst(OpenPropertiesRequest, JsonSerializer.SerializeToElement(new { path }));

    // Asks an extension for a link (for example the feedback page) and opens it. Returns false when none is provided.
    internal static async Task<bool> OpenLinkAsync(string request)
    {
        var result = await InvokeFirst(request);
        if (result is not { ValueKind: System.Text.Json.JsonValueKind.String } uri || uri.GetString() is not { } link) return false;
        var launched = await Windows.System.Launcher.LaunchUriAsync(new System.Uri(link));
        return launched;
    }

    // Glyph and shortcut for the feedback menu item, as described by the GitHub extension. Null when it is not loaded.
    internal static async Task<JsonElement?> FeedbackMenuAsync() => await InvokeFirst(FeedbackMenuRequest);

    // True when at least one loaded extension declares a sidebar, so the player can offer it. The view itself may be created later.
    internal static bool HasSidebar => Handles(PlayerEvents.SidebarCapability);

    internal static IEnumerable<ExtensionHost> Hosts => loaded.Values.Select(extension => extension.Host).ToArray();

    // Delivers a player event to the subscribers of a loaded extension.
    internal static void Publish(string extensionId, string eventName, JsonElement? payload = null)
    {
        if (loaded.TryGetValue(extensionId, out var extension)) extension.Host.Publish(eventName, payload);
    }

    // Delivers a player event to every loaded extension that subscribes to it. The player does not name any extension.
    internal static void Broadcast(string eventName, JsonElement? payload = null)
    {
        foreach (var extension in loaded.Values) extension.Host.Publish(eventName, payload);
    }
}
