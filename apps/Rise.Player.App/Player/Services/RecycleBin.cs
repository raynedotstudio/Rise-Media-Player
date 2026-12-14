using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Rise.App.Player.Services;

// Moves files to the Recycle Bin so a removal can still be undone from the bin.
internal static class RecycleBin
{
    private const uint FoDelete = 0x0003;
    private const ushort FofAllowUndo = 0x0040;
    private const ushort FofNoConfirmation = 0x0010;
    private const ushort FofSilent = 0x0004;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        // Win32 BOOL is 4 bytes; a .NET bool marshals as 1 byte and misaligns the struct.
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShQueryRecycleBinInfo
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref ShFileOpStruct fileOp);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? root, ref ShQueryRecycleBinInfo info);

    // Tries each file on its own. Files the bin accepts are moved there; files it refuses are left in place
    // and returned so the caller can ask the user before deleting them permanently.
    internal static IReadOnlyList<string> MoveToBin(IEnumerable<string> paths)
    {
        var blocked = new List<string>();
        foreach (var path in paths.Where(File.Exists).Select(Path.GetFullPath))
        {
            if (!VolumeHasBin(path) || !TryMoveToBin(path)) blocked.Add(path);
        }
        return blocked;
    }

    // Windows reports a successful delete even on volumes without a bin, so the bin must be checked first.
    private static bool VolumeHasBin(string path)
    {
        var info = new ShQueryRecycleBinInfo { cbSize = Marshal.SizeOf<ShQueryRecycleBinInfo>() };
        return SHQueryRecycleBin(Path.GetPathRoot(path), ref info) == 0;
    }

    private static bool TryMoveToBin(string path)
    {
        // SHFileOperation expects a double-null-terminated list of paths.
        var operation = new ShFileOpStruct
        {
            wFunc = FoDelete,
            pFrom = path + "\0\0",
            fFlags = FofAllowUndo | FofNoConfirmation | FofSilent,
        };

        return SHFileOperation(ref operation) == 0 && operation.fAnyOperationsAborted == 0;
    }
}
