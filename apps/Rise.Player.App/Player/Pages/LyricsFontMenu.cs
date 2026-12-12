using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Rise.App.Player.Extensions;
using Rise.App.Player.Services;

namespace Rise.App.Player;

// Right-click menu on the lyrics button. Each choice is sent straight to the lyrics extension, which applies it to the panel.
internal static class LyricsFontMenu
{
    private const double DefaultSize = 24;

    // The first entry is the app default, stored as an empty family name.
    private static readonly (string Display, string Family)[] Fonts =
    {
        ("Default", ""),
        ("Segoe UI", "Segoe UI"),
        ("Segoe UI Variable", "Segoe UI Variable"),
        ("Georgia", "Georgia"),
        ("Times New Roman", "Times New Roman"),
        ("Arial", "Arial"),
        ("Verdana", "Verdana"),
        ("Calibri", "Calibri"),
        ("Trebuchet MS", "Trebuchet MS"),
        ("Consolas", "Consolas"),
        ("Cascadia Code", "Cascadia Code"),
    };

    private static readonly double[] Sizes = { 16, 20, 24, 28, 32, 40 };

    internal static MenuFlyout Create()
    {
        var flyout = new MenuFlyout();
        var fontItems = new List<ToggleMenuFlyoutItem>();
        var sizeItems = new List<ToggleMenuFlyoutItem>();

        flyout.Opening += async (_, _) =>
        {
            var values = await ExtensionRegistry.InvokeFirst(LyricsSettingsRequests.Get);
            var family = ReadString(values, "fontFamily");
            var size = ReadNumber(values, "fontSize", DefaultSize);
            foreach (var item in fontItems) item.IsChecked = (string)item.Tag == family;
            foreach (var item in sizeItems) item.IsChecked = (double)item.Tag == size;
        };

        flyout.Items.Add(new MenuFlyoutSubItem { Text = Strings.Get("Lyrics_Font_Family.Text") });
        var fontMenu = (MenuFlyoutSubItem)flyout.Items[^1];
        foreach (var (display, family) in Fonts)
        {
            var item = new ToggleMenuFlyoutItem { Text = display, Tag = family };
            item.Click += (sender, e) => { _ = ErrorDialog.Guard(((FrameworkElement)sender).XamlRoot, () => Save(family: family)); };
            fontItems.Add(item);
            fontMenu.Items.Add(item);
        }

        flyout.Items.Add(new MenuFlyoutSubItem { Text = Strings.Get("Lyrics_Font_Size.Text") });
        var sizeMenu = (MenuFlyoutSubItem)flyout.Items[^1];
        foreach (var size in Sizes)
        {
            var item = new ToggleMenuFlyoutItem { Text = size.ToString("0"), Tag = size };
            item.Click += (sender, e) => { _ = ErrorDialog.Guard(((FrameworkElement)sender).XamlRoot, () => Save(size: size)); };
            sizeItems.Add(item);
            sizeMenu.Items.Add(item);
        }

        flyout.Items.Add(new MenuFlyoutSeparator());
        var reset = new MenuFlyoutItem { Text = Strings.Get("Lyrics_Font_Reset.Text") };
        reset.Click += (_, _) => _ = ExtensionRegistry.InvokeFirst(LyricsSettingsRequests.Reset);
        flyout.Items.Add(reset);

        return flyout;
    }

    // Sends only the value that changed. The other value is read from the extension so it is kept.
    private static async Task Save(string? family = null, double? size = null)
    {
        var current = await ExtensionRegistry.InvokeFirst(LyricsSettingsRequests.Get);
        var values = new JsonObject
        {
            ["fontFamily"] = family ?? ReadString(current, "fontFamily"),
            ["fontSize"] = size ?? ReadNumber(current, "fontSize", DefaultSize),
        };
        await ExtensionRegistry.InvokeFirst(LyricsSettingsRequests.Set, JsonSerializer.SerializeToElement(values));
    }

    private static string ReadString(JsonElement? values, string name) =>
        values is { } v && v.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";

    private static double ReadNumber(JsonElement? values, string name, double fallback) =>
        values is { } v && v.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : fallback;
}
