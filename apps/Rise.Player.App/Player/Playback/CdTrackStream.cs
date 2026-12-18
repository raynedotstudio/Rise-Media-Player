using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Rise.App.Player;

// A seekable virtual WAV file backed by a CD-DA track. mpv reads it through the custom stream protocol.
internal sealed class CdTrackStream : IDisposable
{
    private const int HeaderSize = 44;
    private const int CacheSectors = 16;
    private readonly CdDrive drive;
    private readonly int startLba;
    private readonly int sectorCount;
    private readonly byte[] header = new byte[HeaderSize];
    private readonly byte[] cache = new byte[CacheSectors * CdDrive.AudioSectorBytes];
    private long position;
    private int cacheStartSector = -1;
    private int cacheSectorCount;

    internal long Length { get; }

    internal CdTrackStream(string device, int trackNumber)
    {
        drive = CdDrive.Open(device);
        try
        {
            var toc = drive.ReadToc();
            var track = toc.Tracks.FirstOrDefault(candidate =>
                candidate.Number == trackNumber && candidate.IsAudio && candidate.SectorCount > 0)
                ?? throw new InvalidDataException($"Audio CD track {trackNumber} was not found.");
            startLba = track.StartLba;
            sectorCount = track.SectorCount;
            var dataSize = (long)sectorCount * CdDrive.AudioSectorBytes;
            Length = HeaderSize + dataSize;
            WriteWavHeader(header, (uint)dataSize);
        }
        catch
        {
            drive.Dispose();
            throw;
        }
    }

    internal long Seek(long offset)
    {
        if (offset < 0 || offset > Length) return -1;
        position = offset;
        return offset;
    }

    internal long Read(IntPtr destination, ulong count)
    {
        if (count == 0) return 0;
        var remaining = Math.Min((long)Math.Min(count, int.MaxValue), Length - position);
        long written = 0;
        while (written < remaining)
        {
            if (position < HeaderSize)
            {
                var headerBytes = (int)Math.Min(HeaderSize - position, remaining - written);
                Marshal.Copy(header, (int)position, IntPtr.Add(destination, (int)written), headerBytes);
                position += headerBytes;
                written += headerBytes;
                continue;
            }

            var dataPosition = position - HeaderSize;
            var sector = (int)(dataPosition / CdDrive.AudioSectorBytes);
            var offsetInSector = (int)(dataPosition % CdDrive.AudioSectorBytes);
            if (!EnsureCache(sector)) return written > 0 ? written : -1;

            var cacheOffset = (sector - cacheStartSector) * CdDrive.AudioSectorBytes + offsetInSector;
            var available = cacheSectorCount * CdDrive.AudioSectorBytes - cacheOffset;
            var take = (int)Math.Min(remaining - written, available);
            Marshal.Copy(cache, cacheOffset, IntPtr.Add(destination, (int)written), take);
            position += take;
            written += take;
        }
        return written;
    }

    private bool EnsureCache(int sector)
    {
        if (sector >= cacheStartSector && sector < cacheStartSector + cacheSectorCount) return true;
        var remaining = sectorCount - sector;
        if (remaining <= 0) return false;

        var wanted = Math.Min(CacheSectors, remaining);
        if (!drive.ReadAudioSectors(startLba + sector, wanted, cache)) return false;
        cacheStartSector = sector;
        cacheSectorCount = wanted;
        return true;
    }

    private static void WriteWavHeader(byte[] target, uint dataSize)
    {
        "RIFF"u8.CopyTo(target.AsSpan(0));
        BinaryPrimitives.WriteUInt32LittleEndian(target.AsSpan(4), 36 + dataSize);
        "WAVE"u8.CopyTo(target.AsSpan(8));
        "fmt "u8.CopyTo(target.AsSpan(12));
        BinaryPrimitives.WriteUInt32LittleEndian(target.AsSpan(16), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(target.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(target.AsSpan(22), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(target.AsSpan(24), 44100);
        BinaryPrimitives.WriteUInt32LittleEndian(target.AsSpan(28), 176400);
        BinaryPrimitives.WriteUInt16LittleEndian(target.AsSpan(32), 4);
        BinaryPrimitives.WriteUInt16LittleEndian(target.AsSpan(34), 16);
        "data"u8.CopyTo(target.AsSpan(36));
        BinaryPrimitives.WriteUInt32LittleEndian(target.AsSpan(40), dataSize);
    }

    public void Dispose() => drive.Dispose();
}
