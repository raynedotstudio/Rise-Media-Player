using System;
using System.Diagnostics;

namespace Rise.App.Player.Services;

// Launches Explorer. Errors are thrown so each caller can report them in its own way.
internal static class ShellLauncher
{
    internal static void RevealInExplorer(string path) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });

    internal static void OpenFolderInExplorer(string folder) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });

    // Opens the Advanced Metadata Manager convert window for the file, the same action as the Explorer Convert item.
    internal static void OpenConvert(string path) =>
        Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--amm-convert \"{path}\"") { UseShellExecute = true });
}
