using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Rise.App.Player;
using Rise.App.Player.Services;
using Rise.Amm;

namespace Rise.App.Services;

// Explorer context-menu registration is Windows-only, so the desktop head has no menu to refresh.
internal sealed class DesktopShellIntegration : IShellIntegration
{
    public void RefreshShellMenu() { }

    public void OpenFolder(string path)
    {
        if (OperatingSystem.IsMacOS()) DesktopProcess.Start("open", path);
        else if (OperatingSystem.IsLinux()) DesktopProcess.Start("xdg-open", path);
    }
}

// Desktop media controls are not yet bridged to macOS Now Playing or Linux MPRIS.
internal sealed class DesktopMediaControls : IMediaControls
{
    public event EventHandler<TransportCommand>? CommandRequested;

    public void SetPlaybackStatus(bool isPlaying, bool hasMedia) { }

    public void SetMetadata(string title, string artist, string album, byte[]? albumArt, bool isStream) { }

    public void Dispose() { }
}

// Shell-side property actions. Uses the OS default handlers; the Windows property sheet is Windows-only.
internal sealed class DesktopMediaPropertyStorage : IMediaPropertyStorage
{
    public Task<byte[]?> PickArtworkAsync() => Task.FromResult<byte[]?>(null);

    public Task ExportArtworkAsync(byte[] artwork, string suggestedName) => Task.CompletedTask;

    public Task<string?> PickLrcLyricsAsync() => Task.FromResult<string?>(null);

    public Task<string?> PickSaveDestinationAsync(string suggestedName, string extension, string fileTypeLabel) =>
        Task.FromResult<string?>(null);

    public string GetDefaultAppName(string extensionOrPath) => string.Empty;

    public void OpenFileLocation(string path)
    {
        if (OperatingSystem.IsMacOS()) DesktopProcess.Start("open", "-R", path);
        else if (OperatingSystem.IsLinux()) DesktopProcess.Start("xdg-open", Path.GetDirectoryName(path) ?? path);
    }

    public void OpenFile(string path) => OpenWithDefaultApp(path);

    public void OpenWindowsProperties(string path) { }

    public void OpenWithDialog(string path) => OpenWithDefaultApp(path);

    private static void OpenWithDefaultApp(string path)
    {
        if (OperatingSystem.IsMacOS()) DesktopProcess.Start("open", path);
        else if (OperatingSystem.IsLinux()) DesktopProcess.Start("xdg-open", path);
    }
}
