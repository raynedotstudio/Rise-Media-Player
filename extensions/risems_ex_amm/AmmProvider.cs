using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Rise.Lyrics;

namespace Rise.Amm;

// Entry point the host loads from the installed .risex. Opens AMM windows and reads or writes tags on the host's behalf.
public sealed class AmmProvider : IAmmProvider
{
    private PropertiesWindow? propertiesWindow;
    private ConvertWindow? convertWindow;

    public bool ShowProperties(
        MediaTagData data,
        Func<IntPtr, IMediaPropertyStorage> storageFactory,
        Func<MediaTagUpdate, Task<(bool Success, string? Error)>> saveAsync,
        ILyricsProvider? lyricsProvider,
        Action? closed = null)
    {
        try
        {
            propertiesWindow?.Close();
            propertiesWindow = new PropertiesWindow(data, storageFactory, saveAsync, lyricsProvider);
            propertiesWindow.Closed += (_, _) =>
            {
                propertiesWindow = null;
                closed?.Invoke();
            };
            propertiesWindow.Activate();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool ShowConvert(
        string sourcePath,
        bool isVideo,
        Func<IntPtr, IMediaPropertyStorage> storageFactory,
        IMediaConverter converter,
        Action? closed = null)
    {
        try
        {
            if (convertWindow != null)
            {
                convertWindow.Activate();
                return true;
            }
            convertWindow = new ConvertWindow(sourcePath, isVideo, storageFactory, converter);
            convertWindow.Closed += (_, _) =>
            {
                convertWindow = null;
                closed?.Invoke();
            };
            convertWindow.Activate();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public MediaTagData Read(MediaTagInput input, string? defaultAppName = null) =>
        MediaTagService.Read(input, defaultAppName);

    public Task SaveAsync(MediaTagUpdate update) => MediaTagService.SaveAsync(update);

    public void CopyMetadata(string sourcePath, string destinationPath) =>
        MediaTagService.CopyMetadata(sourcePath, destinationPath);
}
