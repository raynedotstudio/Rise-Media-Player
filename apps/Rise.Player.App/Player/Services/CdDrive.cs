using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Rise.App.Player;

// Raw access to an optical drive: table of contents, CD-TEXT and CD-DA sector reads.
// libmpv's bundled build has no cdda protocol, so audio is read here and fed to mpv as a virtual WAV stream.
internal sealed class CdDrive : IDisposable
{
    private const uint GenericRead = 0x80000000;
    private const uint ShareReadWrite = 0x00000003;
    private const uint OpenExisting = 3;
    private const uint IoctlRawRead = 0x0002403E;
    private const uint IoctlReadTocEx = 0x00024054;
    private const int TocBufferSize = 804;
    private const int CdTextBufferSize = 65536;
    private const int CdTextFormat = 5;
    private const int TrackModeCdda = 2;
    private const int RawReadRetries = 3;
    private const int RawReadRetryDelayMs = 15;
    private const int MaxSessionGapSectors = 150;
    private const int SilenceScanSectors = 16;
    internal const int AudioSectorBytes = 2352;

    private readonly SafeFileHandle handle;

    private CdDrive(SafeFileHandle handle) => this.handle = handle;

    internal static CdDrive Open(string driveName)
    {
        var device = DiscHelper.NormalizeDriveName(driveName);
        if (device.Length == 0) throw new ArgumentException("Invalid CD drive name.", nameof(driveName));

        var raw = CreateFileW(@"\\.\" + device, GenericRead, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (raw == new IntPtr(-1))
        {
            var error = new Win32Exception(Marshal.GetLastWin32Error());
            throw new IOException($"Unable to open CD drive {device}: {error.Message}", error);
        }
        return new CdDrive(new SafeFileHandle(raw, ownsHandle: true));
    }

    internal CdToc ReadToc()
    {
        var request = new byte[4]; // Format 0 (TOC), logical block addresses.
        var buffer = new byte[TocBufferSize];
        if (!DeviceIoControlBuffered(handle, IoctlReadTocEx, request, request.Length, buffer, buffer.Length, out var returned, IntPtr.Zero))
            throw new IOException($"Unable to read the disc table of contents: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");

        var length = Math.Min(returned, buffer.Length);
        var toc = CdToc.TryParse(buffer.AsSpan(0, length))
            ?? throw new InvalidDataException("The disc table of contents could not be read.");
        return RecoverInvalidToc(toc);
    }

    // Some virtual drives report all track start addresses as zero while keeping the track flags and lead-out intact.
    // Rebuild usable track boundaries from the real disc layout so audio tracks can still be listed and played.
    private CdToc RecoverInvalidToc(CdToc toc)
    {
        var audioTracks = toc.Tracks.Where(track => track.IsAudio).ToArray();
        if (audioTracks.Length == 0 || audioTracks.All(track => track.SectorCount > 0)) return toc;

        var leadOut = toc.LeadOutLba;
        if (leadOut <= 1) return toc;
        var audioStart = Math.Max(0, audioTracks.Min(track => track.StartLba));

        var audioEnd = leadOut;
        var dataStart = -1;
        if (toc.Tracks.Any(track => !track.IsAudio) && IsDataSector(leadOut - 1))
        {
            dataStart = FindFirstDataSector(leadOut - 1);
            if (dataStart > audioStart) audioEnd = TrimTrailingSilence(dataStart, audioStart);
        }
        if (audioEnd <= audioStart) return toc;

        var audioCount = audioTracks.Length;
        var rebuilt = new List<CdTocTrack>(toc.Tracks.Count);
        var audioIndex = 0;
        foreach (var track in toc.Tracks)
        {
            if (track.IsAudio)
            {
                var start = audioStart + (int)((long)(audioEnd - audioStart) * audioIndex / audioCount);
                var end = audioStart + (int)((long)(audioEnd - audioStart) * (audioIndex + 1) / audioCount);
                rebuilt.Add(new CdTocTrack(track.Number, start, end - start, true));
                audioIndex++;
            }
            else if (dataStart > 0)
            {
                rebuilt.Add(new CdTocTrack(track.Number, dataStart, Math.Max(0, leadOut - dataStart), false));
            }
            else
            {
                rebuilt.Add(track);
            }
        }
        return new CdToc(toc.FirstTrack, toc.LastTrack, leadOut, rebuilt);
    }

    private int FindFirstDataSector(int lastDataLba)
    {
        var low = 0;
        var high = lastDataLba;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (IsDataSector(middle)) high = middle;
            else low = middle + 1;
        }
        return low;
    }

    private bool IsDataSector(int lba)
    {
        var sector = new byte[AudioSectorBytes];
        if (!ReadAudioSectors(lba, 1, sector) || sector[0] != 0 || sector[11] != 0) return false;
        for (var i = 1; i <= 10; i++)
        {
            if (sector[i] != 0xFF) return false;
        }
        return true;
    }

    // Removes a short trailing silence gap (the usual pre-gap before a data track) from the audio region.
    private int TrimTrailingSilence(int dataStart, int audioStart)
    {
        var limit = Math.Max(audioStart, dataStart - MaxSessionGapSectors);
        var buffer = new byte[SilenceScanSectors * AudioSectorBytes];
        var position = dataStart;
        while (position > limit)
        {
            var start = Math.Max(limit, position - SilenceScanSectors);
            var count = position - start;
            if (!ReadAudioSectors(start, count, buffer)) return position;
            for (var sector = count - 1; sector >= 0; sector--)
            {
                if (!IsSilentSector(buffer, sector * AudioSectorBytes)) return start + sector + 1;
            }
            position = start;
        }
        return limit;
    }

    private static bool IsSilentSector(byte[] buffer, int offset)
    {
        var sector = buffer.AsSpan(offset, AudioSectorBytes);
        for (var i = 0; i < sector.Length; i++)
        {
            if (sector[i] != 0) return false;
        }
        return true;
    }

    // Returns the CD-TEXT descriptors, or null when the disc or drive does not provide CD-TEXT.
    internal byte[]? ReadCdText()
    {
        var request = new byte[4];
        request[0] = CdTextFormat;
        var output = new byte[CdTextBufferSize];
        if (!DeviceIoControlBuffered(handle, IoctlReadTocEx, request, request.Length, output, output.Length, out var returned, IntPtr.Zero))
            return null;
        if (returned < 6) return null;

        var length = ((output[0] << 8) | output[1]) - 2;
        if (length <= 0) return null;
        var descriptorBytes = Math.Min(length, Math.Min(returned, output.Length) - 4);
        var packCount = descriptorBytes / 18;
        if (packCount <= 0) return null;

        var packs = new byte[packCount * 18];
        Array.Copy(output, 4, packs, 0, packs.Length);
        return packs;
    }

    internal unsafe bool ReadAudioSectors(int lba, int sectorCount, byte[] buffer)
    {
        if (lba < 0 || sectorCount <= 0) return false;
        var byteCount = sectorCount * AudioSectorBytes;
        if (buffer.Length < byteCount) return false;

        var request = new RawReadInfo
        {
            // The driver divides DiskOffset by 2048 to get the LBA, even for CD-DA sectors.
            DiskOffset = (long)lba * 2048,
            SectorCount = (uint)sectorCount,
            TrackMode = TrackModeCdda,
        };

        fixed (byte* output = buffer)
        {
            for (var attempt = 0; attempt < RawReadRetries; attempt++)
            {
                if (DeviceIoControlRaw(handle, IoctlRawRead, &request, sizeof(RawReadInfo), output, byteCount, out var returned, IntPtr.Zero)
                    && returned == byteCount)
                    return true;
                if (attempt + 1 < RawReadRetries) Thread.Sleep(RawReadRetryDelayMs);
            }
        }
        return false;
    }

    public void Dispose() => handle.Dispose();

    [StructLayout(LayoutKind.Sequential)]
    private struct RawReadInfo
    {
        public long DiskOffset;
        public uint SectorCount;
        public int TrackMode;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition, uint flags, IntPtr templateFile);

    [DllImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControlBuffered(SafeFileHandle device, uint controlCode,
        byte[]? input, int inputSize, [Out] byte[] output, int outputSize, out int returned, IntPtr overlapped);

    [DllImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern unsafe bool DeviceIoControlRaw(SafeFileHandle device, uint controlCode,
        RawReadInfo* input, int inputSize, byte* output, int outputSize, out int returned, IntPtr overlapped);
}
