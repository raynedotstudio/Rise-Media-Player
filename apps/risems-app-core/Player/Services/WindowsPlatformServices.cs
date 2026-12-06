using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Rise.App.Player.Services;

namespace Rise.App.Player;

// Windows share, clipboard and cast. These stay in the WinUI app because they use DataTransferManager and Windows.Media.Casting.
internal sealed class WindowsShareService : IShareService
{
    private readonly Func<IntPtr> ownerHandle;

    internal WindowsShareService(Func<IntPtr> ownerHandle) => this.ownerHandle = ownerHandle;

    public bool CanShare => true;

    public async Task<bool> ShareFileAsync(string path, string title)
    {
        try
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            DataTransferManagerInterop.ShowShareUi(ownerHandle(), dtm =>
            {
                void Handler(Windows.ApplicationModel.DataTransfer.DataTransferManager s, Windows.ApplicationModel.DataTransfer.DataRequestedEventArgs e)
                {
                    s.DataRequested -= Handler;
                    e.Request.Data.Properties.Title = title;
                    e.Request.Data.SetStorageItems(new[] { file });
                }
                dtm.DataRequested += Handler;
            });
            return true;
        }
        catch
        {
            return false;
        }
    }
}

internal sealed class WindowsClipboardService : IClipboardService
{
    public Task SetTextAsync(string text)
    {
        var pkg = new Windows.ApplicationModel.DataTransfer.DataPackage();
        pkg.SetText(text);
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(pkg);
        return Task.CompletedTask;
    }
}

internal sealed class WindowsCastService : ICastService
{
    private readonly Func<FrameworkElement?> anchor;
    private readonly Func<PlayerViewModel?> model;

    internal WindowsCastService(Func<FrameworkElement?> anchor, Func<PlayerViewModel?> model)
    {
        this.anchor = anchor;
        this.model = model;
    }

    public bool IsSupported => true;

    public void ShowCastFlyout()
    {
        var vm = model();
        if (vm == null) return;
        CastFlyoutHelper.ShowCastFlyout(anchor(), vm);
    }
}
