using System;
using System.Threading.Tasks;
using Windows.System;

namespace Rise.App.Player;

internal sealed class WindowsExternalLauncher : IExternalLauncher
{
    public Task<bool> LaunchUriAsync(Uri uri) => Launcher.LaunchUriAsync(uri).AsTask();

    public async Task<bool> CanLaunchUriAsync(Uri uri)
    {
        var support = await Launcher.QueryUriSupportAsync(uri, LaunchQuerySupportType.Uri);
        return support == LaunchQuerySupportStatus.Available;
    }
}
