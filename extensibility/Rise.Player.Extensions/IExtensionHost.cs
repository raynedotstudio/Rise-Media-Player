using System;
using System.Text.Json;
using System.Threading.Tasks;

namespace Rise.Player.Extensions;

// Given to each extension by the player. Messages are JSON in both directions, so neither side needs a shared type.
public interface IExtensionHost
{
    // Registers a named request the player can make of this extension, e.g. "example.doWork".
    void Handle(string name, Func<JsonElement?, Task<JsonElement?>> handler);

    // Sends a named event to the player, e.g. "example.finished".
    void Raise(string name, JsonElement? payload = null);

    // Subscribes to a named player event, e.g. "player.state" or "player.position".
    void Subscribe(string name, Action<JsonElement?> callback);

    // Asks the player for a service and awaits the answer, e.g. "host.pickArtwork". Returns null when the player does not provide it.
    Task<JsonElement?> Request(string name, JsonElement? payload = null);

    // Places a UI element into a named slot the player exposes, e.g. "player.sidebarPanel".
    // The content is a WinUI UIElement, passed as object so this contract assembly stays free of WinUI.
    void AttachView(string slot, object content);

    // Takes a player-owned object by name, e.g. "player.homePage". Returns null when the player does not provide it.
    object? Take(string name);

    // Adds an entry to the player's Extensions menu. Activating it runs the handler registered under item.Command.
    void AddMenuItem(ExtensionMenuItem item);

    // Storage folder private to this extension. Created on first use.
    string DataFolder { get; }
}
