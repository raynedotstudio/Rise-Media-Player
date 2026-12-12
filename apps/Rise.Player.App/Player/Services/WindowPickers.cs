using System;
using Windows.Storage.Pickers;

namespace Rise.App.Player.Services;

// Creates Windows pickers parented to a window so their dialogs stay modal to the owning window.
internal static class WindowPickers
{
    public static FileOpenPicker FileOpen(IntPtr owner, PickerLocationId location)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = location };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, owner);
        return picker;
    }

    public static FileSavePicker FileSave(IntPtr owner, PickerLocationId location, string suggestedName)
    {
        var picker = new FileSavePicker { SuggestedStartLocation = location, SuggestedFileName = suggestedName };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, owner);
        return picker;
    }

    public static FolderPicker Folder(IntPtr owner, PickerLocationId location)
    {
        var picker = new FolderPicker { SuggestedStartLocation = location };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, owner);
        return picker;
    }
}
