using System.Diagnostics;

namespace Rise.App.Player;

internal sealed class WindowsShellIntegration : IShellIntegration
{
    public void RefreshShellMenu() => WindowsContextMenuRegistrar.Register();

    public void OpenFolder(string path) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
}
