using System;

namespace Rise.App.Player;

// Platform shell hooks, such as registering Explorer or Finder context-menu entries.
public interface IShellIntegration
{
    void RefreshShellMenu();

    void OpenFolder(string path);
}

public static class ShellIntegration
{
    private static IShellIntegration? current;

    public static void Register(IShellIntegration integration) => current = integration;

    public static void RefreshShellMenu()
    {
        try { current?.RefreshShellMenu(); }
        catch (Exception) { }
    }

    public static void OpenFolder(string path)
    {
        try { current?.OpenFolder(path); }
        catch (Exception) { }
    }
}
