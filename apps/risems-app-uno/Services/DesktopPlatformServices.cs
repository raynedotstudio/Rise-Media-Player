using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Rise.App.Player.Services;

namespace Rise.App.Services;

// Share surface for macOS and Linux. Reveals the file in Finder or the file manager,
// since neither platform offers a generic share sheet to a desktop app.
internal sealed class DesktopShareService : IShareService
{
    public bool CanShare => OperatingSystem.IsMacOS() || OperatingSystem.IsLinux();

    public Task<bool> ShareFileAsync(string path, string title)
    {
        if (!File.Exists(path)) return Task.FromResult(false);

        if (OperatingSystem.IsMacOS())
            return Task.FromResult(Start("open", "-R", path));

        if (OperatingSystem.IsLinux())
        {
            var folder = Path.GetDirectoryName(path);
            return Task.FromResult(!string.IsNullOrEmpty(folder) && Start("xdg-open", folder));
        }

        return Task.FromResult(false);
    }

    private static bool Start(string fileName, params string[] args) => DesktopProcess.Start(fileName, args);
}

// Launches OS helpers without a shell. Returns false if the helper is missing or fails to start.
internal static class DesktopProcess
{
    public static bool Start(string fileName, params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo(fileName) { UseShellExecute = false };
            foreach (var arg in args) info.ArgumentList.Add(arg);
            using var process = Process.Start(info);
            return process is not null;
        }
        catch (Exception)
        {
            return false;
        }
    }
}

// Clipboard for macOS (pbcopy) and Linux (wl-copy under Wayland, xclip under X11).
internal sealed class DesktopClipboardService : IClipboardService
{
    public async Task SetTextAsync(string text)
    {
        if (OperatingSystem.IsMacOS())
        {
            await PipeToAsync("pbcopy", Array.Empty<string>(), text);
        }
        else if (OperatingSystem.IsLinux())
        {
            var wayland = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY");
            if (!string.IsNullOrEmpty(wayland))
                await PipeToAsync("wl-copy", Array.Empty<string>(), text);
            else
                await PipeToAsync("xclip", new[] { "-selection", "clipboard" }, text);
        }
    }

    private static async Task PipeToAsync(string fileName, string[] args, string text)
    {
        try
        {
            var info = new ProcessStartInfo(fileName)
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
            };
            foreach (var arg in args) info.ArgumentList.Add(arg);
            using var process = Process.Start(info);
            if (process is null) return;
            await process.StandardInput.WriteAsync(text);
            process.StandardInput.Close();
            await process.WaitForExitAsync();
        }
        catch (Exception)
        {
            // The clipboard tool is optional on this system; leave the clipboard unchanged.
        }
    }
}

// Device casting is a Windows-only surface. Other desktops report it as unsupported.
internal sealed class DesktopCastService : ICastService
{
    public bool IsSupported => false;

    public void ShowCastFlyout() { }
}
