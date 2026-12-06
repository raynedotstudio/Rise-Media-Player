using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Rise.App.Player;

namespace Rise.App.Services;

// Desktop pickers are not yet wired to native dialogs. The shell supplies the path, so these return what the user has entered.
internal sealed class DesktopFilePicker : IFilePicker
{
    private readonly Func<IReadOnlyList<string>> pending;

    public DesktopFilePicker(Func<IReadOnlyList<string>> pending) => this.pending = pending;

    public Task<IReadOnlyList<string>> PickAsync() => Task.FromResult(pending());
}

internal sealed class DesktopFolderPicker : IFolderPicker
{
    private readonly Func<string?> pending;

    public DesktopFolderPicker(Func<string?> pending) => this.pending = pending;

    public async Task<IReadOnlyList<string>> PickAsync()
    {
        var folder = pending();
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return Array.Empty<string>();
        return await MediaFormats.ReadFolderAsync(folder);
    }
}

internal sealed class DesktopUiDispatcher : IUiDispatcher
{
    private readonly Microsoft.UI.Dispatching.DispatcherQueue queue;

    public DesktopUiDispatcher(Microsoft.UI.Dispatching.DispatcherQueue queue) => this.queue = queue;

    public void Enqueue(Action action)
    {
        if (!queue.TryEnqueue(() => action()))
            System.Diagnostics.Debug.WriteLine("The player window closed before a playback notification could be displayed.");
    }
}
