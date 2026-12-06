using System;
using Rise.Amm;
using Rise.App.Player;

namespace Rise.App.Player.Services;

// Per-OS factories the shared shell uses to create its native integrations.
public static class ShellPlatform
{
    public static Func<IntPtr, IFilePicker>? FilePickerFactory { get; private set; }
    public static Func<IntPtr, IFolderPicker>? FolderPickerFactory { get; private set; }
    public static Func<object, IUiDispatcher>? DispatcherFactory { get; private set; }
    public static Func<IntPtr, IMediaControls?>? MediaControlsFactory { get; private set; }
    public static Func<IntPtr, IMediaPropertyStorage>? PropertyStorageFactory { get; private set; }

    public static void Register(
        Func<IntPtr, IFilePicker> filePicker,
        Func<IntPtr, IFolderPicker> folderPicker,
        Func<object, IUiDispatcher> dispatcher,
        Func<IntPtr, IMediaControls?> mediaControls,
        Func<IntPtr, IMediaPropertyStorage> propertyStorage)
    {
        FilePickerFactory = filePicker;
        FolderPickerFactory = folderPicker;
        DispatcherFactory = dispatcher;
        MediaControlsFactory = mediaControls;
        PropertyStorageFactory = propertyStorage;
    }
    }
