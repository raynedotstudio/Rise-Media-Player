using Microsoft.UI.Dispatching;
using Rise.Amm;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.Storage.Pickers;
using Rise.App.Player.Services;

namespace Rise.App.Player;

internal sealed class WindowsFilePicker(IntPtr owner) : IFilePicker
{
    public async Task<IReadOnlyList<string>> PickAsync()
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, owner);
        foreach (var extension in MediaFormats.Extensions) picker.FileTypeFilter.Add(extension);
        var files = await picker.PickMultipleFilesAsync();
        return files.Select(file => file.Path).ToArray();
    }
}

internal sealed class WindowsFolderPicker(IntPtr owner) : IFolderPicker
{
    public async Task<IReadOnlyList<string>> PickAsync()
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.MusicLibrary };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, owner);
        var folder = await picker.PickSingleFolderAsync();
        if (folder == null) return Array.Empty<string>();
        return await MediaFormats.ReadFolderAsync(folder.Path);
    }
}

internal sealed class UiDispatcher(DispatcherQueue queue) : IUiDispatcher
{
    public void Enqueue(Action action)
    {
        if (!queue.TryEnqueue(() => action()))
            System.Diagnostics.Debug.WriteLine("The player window closed before a playback notification could be displayed.");
    }
}

internal sealed class WindowsMediaPropertyStorage(IntPtr owner) : IMediaPropertyStorage
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellExecuteInfo
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public string? lpVerb;
        public string? lpFile;
        public string? lpParameters;
        public string? lpDirectory;
        public int nShow;
        public IntPtr hInstApp;
        public IntPtr lpIDList;
        public string? lpClass;
        public IntPtr hkeyClass;
        public uint dwHotKey;
        public IntPtr hIcon;
        public IntPtr hProcess;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ShellExecuteEx(ref ShellExecuteInfo lpExecInfo);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, SetLastError = false)]
    private static extern uint AssocQueryString(uint flags, uint str, string pszAssoc, string? pszExtra,
        System.Text.StringBuilder? pszOut, ref uint pcchOut);

    public async Task<byte[]?> PickArtworkAsync()
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, owner);
        picker.FileTypeFilter.Add(".png");
        picker.FileTypeFilter.Add(".jpg");
        picker.FileTypeFilter.Add(".jpeg");
        picker.FileTypeFilter.Add(".bmp");
        var picked = await picker.PickSingleFileAsync();
        return picked == null ? null : await System.IO.File.ReadAllBytesAsync(picked.Path);
    }

    public async Task ExportArtworkAsync(byte[] artwork, string suggestedName)
    {
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.PicturesLibrary,
            SuggestedFileName = suggestedName
        };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, owner);
        picker.FileTypeChoices.Add(Strings.Get("Picker_Png.Text"), new List<string> { ".png" });
        picker.FileTypeChoices.Add(Strings.Get("Picker_Jpeg.Text"), new List<string> { ".jpg" });
        var target = await picker.PickSaveFileAsync();
        if (target != null)
            await System.IO.File.WriteAllBytesAsync(target.Path, artwork);
    }

    public async Task<string?> PickLrcLyricsAsync()
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, owner);
        picker.FileTypeFilter.Add(".lrc");
        picker.FileTypeFilter.Add(".txt");
        var picked = await picker.PickSingleFileAsync();
        return picked == null ? null : await System.IO.File.ReadAllTextAsync(picked.Path);
    }

    public async Task<string?> PickSaveDestinationAsync(string suggestedName, string extension, string fileTypeLabel)
    {
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.VideosLibrary,
            SuggestedFileName = suggestedName
        };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, owner);
        picker.FileTypeChoices.Add(fileTypeLabel, new List<string> { extension });
        var target = await picker.PickSaveFileAsync();
        return target?.Path;
    }

    public string GetDefaultAppName(string extensionOrPath)
    {
        var ext = System.IO.Path.GetExtension(extensionOrPath);
        if (string.IsNullOrWhiteSpace(ext)) return Strings.Get("Picker_Unknown_App.Text");
        uint length = 0;
        const uint ASSOCSTR_FRIENDLYAPPNAME = 4;
        AssocQueryString(0, ASSOCSTR_FRIENDLYAPPNAME, ext, null, null, ref length);
        if (length == 0) return Strings.Get("Picker_Unknown_App.Text");
        var sb = new System.Text.StringBuilder((int)length);
        var hr = AssocQueryString(0, ASSOCSTR_FRIENDLYAPPNAME, ext, null, sb, ref length);
        return hr == 0 && sb.Length > 0 ? sb.ToString() : Strings.Get("Picker_Unknown_App.Text");
    }

    public void OpenFileLocation(string path)
    {
        if (!System.IO.File.Exists(path)) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch { }
    }

    public void OpenFile(string path)
    {
        if (!System.IO.File.Exists(path)) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch { }
    }

    public void OpenWindowsProperties(string path)
    {
        if (!System.IO.File.Exists(path)) return;
        var info = new ShellExecuteInfo
        {
            cbSize = Marshal.SizeOf<ShellExecuteInfo>(),
            fMask = 0x0000000C,
            hwnd = owner,
            lpVerb = "properties",
            lpFile = path,
            nShow = 5
        };
        ShellExecuteEx(ref info);
    }

    public void OpenWithDialog(string path)
    {
        if (!System.IO.File.Exists(path)) return;
        _ = OpenWithAsync(path);
    }

    private static async System.Threading.Tasks.Task OpenWithAsync(string path)
    {
        try
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            var options = new Windows.System.LauncherOptions { DisplayApplicationPicker = true };
            await Windows.System.Launcher.LaunchFileAsync(file, options);
        }
        catch { }
    }
}
