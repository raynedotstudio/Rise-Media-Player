using System;
using System.IO;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Rise.App.Player.Services;

// Shares a local media file through the Windows share sheet; falls back to copying the path to the clipboard.
internal static class ShareService
{
    public static async Task ShareFileAsync(IntPtr owner, string path, string title)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            DataTransferManagerInterop.ShowShareUi(owner, dtm =>
            {
                void Handler(DataTransferManager sender, DataRequestedEventArgs args)
                {
                    sender.DataRequested -= Handler;
                    args.Request.Data.Properties.Title = string.IsNullOrEmpty(title) ? file.Name : title;
                    args.Request.Data.SetStorageItems(new[] { file });
                }
                dtm.DataRequested += Handler;
            });
        }
        catch (Exception ex)
        {
            AppLog.Append("share.log", $"Share sheet unavailable, copying path instead: {ex}");
            await CopyPathAsync(path);
        }
    }

    // Shows the error dialog only when the clipboard fallback also fails, since the path is then not shared at all.
    private static async Task CopyPathAsync(string path)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(path);
            Clipboard.SetContent(package);
        }
        catch (Exception ex)
        {
            AppLog.Append("share.log", $"Clipboard copy failed: {ex}");
            await ErrorDialog.ShowAsync(null, ex);
        }
    }
}
