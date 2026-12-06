using System;
using System.Threading.Tasks;

namespace Rise.App.Player.Services;

// OS media integration: Windows SMTC, macOS Now Playing, Linux MPRIS.
public interface IMediaControls : IDisposable
{
    event EventHandler<TransportCommand>? CommandRequested;
    void SetPlaybackStatus(bool isPlaying, bool hasMedia);
    void SetMetadata(string title, string artist, string album, byte[]? albumArt, bool isStream);
}

// Shares a local media file through the OS share surface. Returns false when unsupported.
public interface IShareService
{
    bool CanShare { get; }
    Task<bool> ShareFileAsync(string path, string title);
}

public interface IClipboardService
{
    Task SetTextAsync(string text);
}

// Device casting. Only Windows exposes a casting surface; other platforms report unsupported.
public interface ICastService
{
    bool IsSupported { get; }
    void ShowCastFlyout();
}

// Per-OS services are registered once at startup, the same way LocalSettingsStore and ExternalLauncher are.
public static class PlatformServiceStore
{
    public static IShareService Share { get; private set; } = new NullShareService();
    public static IClipboardService Clipboard { get; private set; } = new NullClipboardService();
    public static ICastService Cast { get; private set; } = new NullCastService();

    public static void Register(IShareService? share = null, IClipboardService? clipboard = null, ICastService? cast = null)
    {
        Share = share ?? Share;
        Clipboard = clipboard ?? Clipboard;
        Cast = cast ?? Cast;
    }

    private sealed class NullShareService : IShareService
    {
        public bool CanShare => false;
        public Task<bool> ShareFileAsync(string path, string title) => Task.FromResult(false);
    }

    private sealed class NullClipboardService : IClipboardService
    {
        public Task SetTextAsync(string text) => Task.CompletedTask;
    }

    private sealed class NullCastService : ICastService
    {
        public bool IsSupported => false;
        public void ShowCastFlyout() { }
    }
}
