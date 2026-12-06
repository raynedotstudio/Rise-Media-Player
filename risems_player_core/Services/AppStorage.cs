using System;
using System.IO;

namespace Rise.App.Player;

// Per-user data folder for the player. Hosts can override the default (for example, packaged WinUI apps use their app data folder).
public static class AppStorage
{
    private static string? overrideRoot;

    public static string Root
    {
        get
        {
            var root = overrideRoot ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RiseMediaPlayer");
            Directory.CreateDirectory(root);
            return root;
        }
    }

    public static void SetRoot(string path) => overrideRoot = path;
}
