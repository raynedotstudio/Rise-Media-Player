using System;
using System.Buffers.Binary;
using System.IO;

namespace Rise.App.Player;

// Detects 360° (spherical) video from container metadata only, so ordinary videos never enter 360 mode.
// MP4/MOV: the sv3d and st3d boxes, or the XMP "GSpherical:Spherical" flag, inside moov and uuid boxes.
// Matroska/WebM: a ProjectionType element set to equirectangular (1) in the track headers.
internal static class SphericalVideoDetector
{
    private const int MaxContainerBox = 32 << 20;
    private const int MatroskaHeaderBytes = 1 << 20;

    internal static bool IsSpherical(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
        try
        {
            using var stream = File.OpenRead(path);
            return IsSpherical(stream, Path.GetExtension(path));
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    internal static bool IsSpherical(Stream stream, string extension)
    {
        if (extension.Equals(".mkv", StringComparison.OrdinalIgnoreCase) || extension.Equals(".webm", StringComparison.OrdinalIgnoreCase))
            return HasMatroskaProjection(stream);
        if (extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase) || extension.Equals(".m4v", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".mov", StringComparison.OrdinalIgnoreCase))
            return HasMp4SphericalMetadata(stream);
        return false;
    }

    private static bool HasMp4SphericalMetadata(Stream stream)
    {
        var header = new byte[16];
        long offset = 0;
        while (offset + 8 <= stream.Length)
        {
            stream.Position = offset;
            if (!ReadExactly(stream, header, 0, 8)) return false;
            long size = BinaryPrimitives.ReadUInt32BigEndian(header);
            long headerSize = 8;
            if (size == 1)
            {
                if (!ReadExactly(stream, header, 8, 8)) return false;
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(8));
                headerSize = 16;
            }
            else if (size == 0)
            {
                size = stream.Length - offset;
            }
            if (size < headerSize) return false;
            size = Math.Min(size, stream.Length - offset);

            var type = header.AsSpan(4, 4);
            if (type.SequenceEqual("moov"u8) || type.SequenceEqual("uuid"u8))
            {
                var payload = size - headerSize;
                if (payload > 0 && payload <= MaxContainerBox && ContainsSphericalMarker(stream, offset + headerSize, (int)payload))
                    return true;
            }
            offset += size;
        }
        return false;
    }

    private static bool ContainsSphericalMarker(Stream stream, long start, int length)
    {
        var buffer = new byte[length];
        stream.Position = start;
        if (!ReadExactly(stream, buffer, 0, length)) return false;
        return buffer.AsSpan().IndexOf("sv3d"u8) >= 0
            || buffer.AsSpan().IndexOf("st3d"u8) >= 0
            || buffer.AsSpan().IndexOf("<GSpherical:Spherical>true"u8) >= 0;
    }

    private static bool HasMatroskaProjection(Stream stream)
    {
        var length = (int)Math.Min(stream.Length, MatroskaHeaderBytes);
        var buffer = new byte[length];
        stream.Position = 0;
        return ReadExactly(stream, buffer, 0, length)
            && buffer.AsSpan().IndexOf(new byte[] { 0x76, 0x71, 0x81, 0x01 }) >= 0;
    }

    private static bool ReadExactly(Stream stream, byte[] buffer, int offset, int count)
    {
        var read = 0;
        while (read < count)
        {
            var n = stream.Read(buffer, offset + read, count - read);
            if (n == 0) return false;
            read += n;
        }
        return true;
    }
}
