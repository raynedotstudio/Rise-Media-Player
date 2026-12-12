using System;
using System.Collections.Generic;

namespace Rise.App.Player.Services;

// Persists the content hub sidebar layout and pane width. The hub window reads and writes through this, not PlayerSettings.
internal static class HubSidebarStore
{
    public static event Action? LayoutChanged
    {
        add => PlayerSettingsStore.Instance.SidebarLayoutChanged += value;
        remove => PlayerSettingsStore.Instance.SidebarLayoutChanged -= value;
    }

    public static List<SidebarSection> LoadLayout() => PlayerSettingsStore.Instance.LoadSidebarLayout();

    public static void SaveLayout(List<SidebarSection> sections) => PlayerSettingsStore.Instance.SaveSidebarLayout(sections);

    public static double LoadPaneWidth(double defaultWidth) => PlayerSettingsStore.Instance.LoadContentHubSidebarWidth(defaultWidth);

    public static void SavePaneWidth(double width) => PlayerSettingsStore.Instance.SaveContentHubSidebarWidth(width);
}
