using System;
using System.Collections.Generic;
using System.Text.Json;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Rise.App.Player.Extensions;

namespace Rise.App.Player.Services;

// Applies the single "Window background" setting to every window, and keeps open windows in step when it changes.
internal static class WindowBackdropService
{
    private static readonly List<WeakReference<Window>> Windows = [];

    static WindowBackdropService()
    {
        PlayerSettings.HubMaterialChanged += _ => Refresh();
    }

    internal static void Apply(Window window)
    {
        Prune();
        Windows.Add(new WeakReference<Window>(window));
        window.SystemBackdrop = Create(PlayerSettingsStore.Instance.HubMaterial);
    }

    internal static SystemBackdrop Create(string material) => material switch
    {
        "Tabbed" => new MicaBackdrop { Kind = MicaKind.BaseAlt },
        "Acrylic" => new DesktopAcrylicBackdrop(),
        _ => new MicaBackdrop { Kind = MicaKind.Base },
    };

    private static void Refresh()
    {
        Prune();
        var material = PlayerSettingsStore.Instance.HubMaterial;
        foreach (var reference in Windows)
        {
            if (reference.TryGetTarget(out var window))
                window.DispatcherQueue.TryEnqueue(() => window.SystemBackdrop = Create(material));
        }
        ExtensionRegistry.Broadcast(PlayerEvents.WindowBackgroundChanged, JsonSerializer.SerializeToElement(material));
    }

    private static void Prune() => Windows.RemoveAll(reference => !reference.TryGetTarget(out _));
}
