using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Rise.App.Player;

namespace Rise.Player.Core.Tests;

[TestClass]
public sealed class SphericalVideoDetectorTests
{
    [TestMethod]
    public void Mp4WithSv3dInsideMoovIsSpherical()
    {
        var file = Concat(Box("ftyp", Ascii("isom")),
            Box("moov", Box("trak", Box("avc1", Box("sv3d", Ascii("svhd"))))));
        Assert.IsTrue(Detect(file, ".mp4"));
    }

    [TestMethod]
    public void Mp4WithXmpSphericalFlagInUuidIsSpherical()
    {
        var file = Concat(Box("ftyp", Ascii("isom")),
            Box("uuid", Ascii("<GSpherical:Spherical>true</GSpherical:Spherical>")));
        Assert.IsTrue(Detect(file, ".mp4"));
    }

    [TestMethod]
    public void Mp4WithoutSphericalMetadataIsNotSpherical()
    {
        var file = Concat(Box("ftyp", Ascii("isom")), Box("moov", Box("trak", Box("avc1"))));
        Assert.IsFalse(Detect(file, ".mp4"));
    }

    [TestMethod]
    public void Mp4WithSphericalMarkerOnlyInMediaDataIsNotSpherical()
    {
        var file = Concat(Box("ftyp", Ascii("isom")), Box("mdat", Ascii("sv3d")));
        Assert.IsFalse(Detect(file, ".mp4"));
    }

    [TestMethod]
    public void MatroskaEquirectangularProjectionIsSpherical()
    {
        var file = new byte[] { 0x1A, 0x45, 0xDF, 0xA3, 0x00, 0x76, 0x71, 0x81, 0x01, 0x00 };
        Assert.IsTrue(Detect(file, ".mkv"));
    }

    [TestMethod]
    public void MatroskaRectangularProjectionIsNotSpherical()
    {
        var file = new byte[] { 0x1A, 0x45, 0xDF, 0xA3, 0x00, 0x76, 0x71, 0x81, 0x00, 0x00 };
        Assert.IsFalse(Detect(file, ".mkv"));
    }

    [TestMethod]
    public void UnsupportedExtensionIsNeverSpherical()
    {
        var file = Concat(Box("ftyp", Ascii("isom")), Box("moov", Box("sv3d")));
        Assert.IsFalse(Detect(file, ".avi"));
    }

    [TestMethod]
    public void MissingFileIsNotSpherical()
    {
        Assert.IsFalse(SphericalVideoDetector.IsSpherical(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".mp4")));
    }

    private static bool Detect(byte[] file, string extension)
    {
        using var stream = new MemoryStream(file);
        return SphericalVideoDetector.IsSpherical(stream, extension);
    }

    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    private static byte[] Box(string type, params byte[][] children) => Box(type, Concat(children));

    private static byte[] Box(string type, byte[] payload)
    {
        var box = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(box, 4);
        payload.CopyTo(box, 8);
        return box;
    }

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);
}
