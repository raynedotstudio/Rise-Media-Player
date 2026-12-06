using Microsoft.Win32;
using System;
using System.Diagnostics;

namespace Rise.App.Player;

// Registers the CD and DVD "Play with" verbs with Windows Explorer. Windows-only.
internal static class WindowsShellVerbs
{
    internal static void RegisterCdDvdVerbs()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            RegisterVerb("AudioCD", "PlayWithRise", "Play with Rise Media Player", $"\"{exe}\" \"cdda://?device=%1\"", exe);
            RegisterVerb("DVD", "PlayWithRise", "Play with Rise Media Player", $"\"{exe}\" \"dvd://?device=%1\"", exe);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Unable to register CD/DVD shell verbs: {ex.Message}");
        }
    }

    private static void RegisterVerb(string progId, string verb, string displayName, string command, string iconPath)
    {
        using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{progId}\shell\{verb}");
        if (key == null) return;
        key.SetValue("", displayName);
        key.SetValue("Icon", $"\"{iconPath}\",0");
        using var cmd = key.CreateSubKey("command");
        cmd?.SetValue("", command);
    }
}
