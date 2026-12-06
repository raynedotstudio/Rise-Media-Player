using System;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace Rise.App.Player;

internal sealed class WindowsPackagePicker : IPackagePicker
{
    private readonly Func<IntPtr> ownerHandle;

    public WindowsPackagePicker(Func<IntPtr> ownerHandle) => this.ownerHandle = ownerHandle;

    public async Task<string> PickSingleFileAsync(string extension)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, ownerHandle());
        picker.FileTypeFilter.Add(extension);
        // A null path means the user cancelled the picker.
        StorageFile file = await picker.PickSingleFileAsync();
        return file?.Path!;
    }
}
