using System;
using System.IO;
using System.Threading.Tasks;
using Rise.App.Player;

namespace Rise.App.Player.Services;

// Captures the current video frame through mpv and hands it to the clipboard or a file.
internal sealed class SnapshotService
{
    private readonly Func<IAdvancedPlaybackService?> advancedService;
    private readonly IClipboardImage clipboardImage;

    public SnapshotService(Func<IAdvancedPlaybackService?> advancedService, IClipboardImage clipboardImage)
    {
        this.advancedService = advancedService;
        this.clipboardImage = clipboardImage;
    }

    // Writes a frame to the path in the given format. Returns false when mpv did not produce the file.
    public bool CaptureToFile(string path, string format = "png")
    {
        var service = advancedService();
        if (service == null) return false;
        service.WriteProperty("screenshot-format", format);
        service.WriteProperty("screenshot-png-compression", "0");
        service.ExecuteCommand($"screenshot-to-file \"{MpvCommandEscape.Quote(path)}\" video");
        return File.Exists(path);
    }

    // Captures a PNG to a temporary file and copies it to the clipboard. Returns false when no frame was captured.
    public async Task<bool> CopyToClipboardAsync()
    {
        var temp = Path.Combine(Path.GetTempPath(), $"rise_snap_{Guid.NewGuid():N}.png");
        if (!CaptureToFile(temp, "png")) return false;
        await clipboardImage.SetImageFromFileAsync(temp);
        return true;
    }
}
