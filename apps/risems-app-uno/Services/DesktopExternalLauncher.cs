using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Rise.App.Player;

namespace Rise.App.Services;

// Opens URIs through the desktop's default handler on Windows, macOS, and Linux.
internal sealed class DesktopExternalLauncher : IExternalLauncher
{
    public Task<bool> LaunchUriAsync(Uri uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            return Task.FromResult(true);
        }
        catch (Exception)
        {
            return Task.FromResult(false);
        }
    }

    public Task<bool> CanLaunchUriAsync(Uri uri) => Task.FromResult(uri.IsAbsoluteUri);
}
