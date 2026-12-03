using System;
using System.Threading.Tasks;
using Rise.Lyrics;

namespace Rise.Amm;

// Implemented by the AMM extension (.risex). The host opens AMM windows and reads tags only through this interface.
public interface IAmmProvider
{
    // Opens the properties window for the given tags. Returns false if the window could not be shown.
    bool ShowProperties(
        MediaTagData data,
        Func<IntPtr, IMediaPropertyStorage> storageFactory,
        Func<MediaTagUpdate, Task<(bool Success, string? Error)>> saveAsync,
        ILyricsProvider? lyricsProvider,
        Action? closed = null);

    // Opens the convert window for a source file. Returns false if the window could not be shown.
    bool ShowConvert(
        string sourcePath,
        bool isVideo,
        Func<IntPtr, IMediaPropertyStorage> storageFactory,
        IMediaConverter converter,
        Action? closed = null);

    MediaTagData Read(MediaTagInput input, string? defaultAppName = null);

    Task SaveAsync(MediaTagUpdate update);

    void CopyMetadata(string sourcePath, string destinationPath);
}
