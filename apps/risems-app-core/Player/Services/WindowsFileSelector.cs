using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace Rise.App.Player;

internal sealed class WindowsFileSelector(Func<IntPtr> ownerHandle) : IFileSelector
{
    public async Task<IReadOnlyList<string>> PickFilesAsync(IReadOnlyList<string> extensions, bool multiple)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, ownerHandle());
        foreach (var ext in extensions) picker.FileTypeFilter.Add(ext);

        if (multiple)
        {
            var files = await picker.PickMultipleFilesAsync();
            return files?.Select(f => f.Path).ToArray() ?? Array.Empty<string>();
        }

        var file = await picker.PickSingleFileAsync();
        return file is null ? Array.Empty<string>() : new[] { file.Path };
    }
}
