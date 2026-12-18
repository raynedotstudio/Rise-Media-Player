using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Rise.DeviceSupport;

namespace Rise.Player.Core.Tests;

[TestClass]
public sealed class AppleDeviceParserTests
{
    [TestMethod]
    public void Parse_ValidTracks_ClassifiesMusicMoviesAndTvShows()
    {
        var musicMhit = BuildMhit(
            mediaType: 0x00000001,
            lengthMs: 215000,
            trackNumber: 3,
            (1, "Around the World"),
            (2, ":iPod_Control:Music:F00:ABCD.mp3"),
            (3, "Homework"),
            (4, "Daft Punk"));

        var movieMhit = BuildMhit(
            mediaType: 0x00000002,
            lengthMs: 5400000,
            trackNumber: 0,
            (1, "Interstella 5555"),
            (2, ":iPod_Control:Music:F01:MOVIE.m4v"));

        var tvMhit = BuildMhit(
            mediaType: 0x00000040,
            lengthMs: 1320000,
            trackNumber: 1,
            (1, "Pilot"),
            (2, ":iPod_Control:Music:F02:EP01.m4v"),
            (18, "Example Show"));

        var db = BuildDatabase(musicMhit, movieMhit, tvMhit);

        var entries = AppleDeviceParser.Parse(db);

        Assert.AreEqual(3, entries.Count);

        Assert.AreEqual(AppleDeviceMediaCategory.Music, entries[0].Category);
        Assert.AreEqual("Around the World", entries[0].Title);
        Assert.AreEqual("Daft Punk", entries[0].Artist);
        Assert.AreEqual("Homework", entries[0].Album);
        Assert.AreEqual(TimeSpan.FromMilliseconds(215000), entries[0].Duration);

        Assert.AreEqual(AppleDeviceMediaCategory.Movie, entries[1].Category);
        Assert.AreEqual("Interstella 5555", entries[1].Title);

        Assert.AreEqual(AppleDeviceMediaCategory.TvShow, entries[2].Category);
        Assert.AreEqual("Pilot", entries[2].Title);
        Assert.AreEqual("Example Show", entries[2].ShowName);
    }

    [TestMethod]
    public void Parse_TruncatedData_DoesNotThrow()
    {
        var entries = AppleDeviceParser.Parse(Encoding.ASCII.GetBytes("mhbd\x10\x00\x00\x00"));
        Assert.AreEqual(0, entries.Count);
    }

    [TestMethod]
    public void ConvertIpodPath_ConvertsColonsToNativePath()
    {
        var path = AppleDeviceParser.ConvertIpodPath(@"E:\", ":iPod_Control:Music:F00:TEST.mp3");
        Assert.AreEqual(Path.Combine(@"E:\", "iPod_Control", "Music", "F00", "TEST.mp3"), path);
    }

    [TestMethod]
    public void DetectDeviceType_IdentifiesAppleModels()
    {
        Assert.AreEqual("iPod classic", AppleDeviceParser.DetectDeviceType("My iPod", "iPod Classic", null));
        Assert.AreEqual("iPod nano", AppleDeviceParser.DetectDeviceType("iPod nano", null, null));
        Assert.AreEqual("iPod shuffle", AppleDeviceParser.DetectDeviceType("iPod shuffle", null, null));
        Assert.AreEqual("iPod touch", AppleDeviceParser.DetectDeviceType("iPod touch", null, null));
        Assert.AreEqual("iPod mini", AppleDeviceParser.DetectDeviceType("iPod mini", null, null));
        Assert.AreEqual("iPhone", AppleDeviceParser.DetectDeviceType("Joseph's iPhone", null, null, "12A8"));
        Assert.AreEqual("iPad", AppleDeviceParser.DetectDeviceType("Joseph's iPad", null, null, "12AB"));
    }

    [TestMethod]
    public void ParseDeviceInfoName_ReadsUtf16Name()
    {
        var bytes = Encoding.Unicode.GetBytes("Joseph's iPod\0\0\0");
        Assert.AreEqual("Joseph's iPod", AppleDeviceParser.ParseDeviceInfoName(bytes));
    }

    [TestMethod]
    public void ParseHardwareInfo_EmptySysInfo_FallsBackToUsbPidSerialAndFirmware()
    {
        var info = AppleDeviceParser.ParseHardwareInfo(
            sysInfoText: null,
            sysInfoExtendedXml: null,
            fallbackName: "Joseph's iPod",
            fallbackModel: "Apple iPod USB Device",
            usbPid: "1261",
            serial: "8K8400352C5",
            firmwareRevision: "1.62");

        Assert.AreEqual("iPod classic", info.DeviceType);
        Assert.AreEqual("6th generation (120 GB)", info.Generation);
        Assert.AreEqual("Silver", info.Color);
        Assert.AreEqual("2.0.1", info.SoftwareVersion);
        Assert.AreEqual("8K8400352C5", info.SerialNumber);
        Assert.AreEqual("ipod/Classic/iPod6-7-Silver.png", AppleDeviceParser.ResolveIconRelativePath(info));
    }

    [TestMethod]
    public void ParseHardwareInfo_IphoneAndIpad_UsesWpdMetadata()
    {
        var iphone = AppleDeviceParser.ParseHardwareInfo(
            sysInfoText: null,
            sysInfoExtendedXml: null,
            fallbackName: "Joseph's iPhone",
            fallbackModel: "Apple iPhone",
            usbPid: "12A8",
            serial: "F2L123456789",
            wpdFirmwareVersion: "18.1",
            wpdModelNumber: "iPhone15,2");

        Assert.AreEqual("iPhone", iphone.DeviceType);
        Assert.AreEqual("18.1", iphone.SoftwareVersion);
        Assert.AreEqual("iPhone15,2", iphone.ModelNumber);
        Assert.AreEqual("F2L123456789", iphone.SerialNumber);
        Assert.AreEqual("iphone/Pro/iphone-14-pro-1.png", AppleDeviceParser.ResolveIconRelativePath(iphone));

        var ipad = AppleDeviceParser.ParseHardwareInfo(
            sysInfoText: null,
            sysInfoExtendedXml: null,
            fallbackName: "iPad Air",
            fallbackModel: "Apple iPad",
            usbPid: "12AB",
            wpdFirmwareVersion: "17.6");

        Assert.AreEqual("iPad", ipad.DeviceType);
        Assert.AreEqual("17.6", ipad.SoftwareVersion);
        Assert.AreEqual("ipad/Standard/ipad.png", AppleDeviceParser.ResolveIconRelativePath(ipad));
    }

    [TestMethod]
    public void ParseHardwareInfo_UdidAnd12CharSerial_InfersModelAndColor()
    {
        var iphoneDuo = AppleDeviceParser.ParseHardwareInfo(
            sysInfoText: null,
            sysInfoExtendedXml: null,
            fallbackName: "Apple iPhone",
            fallbackModel: "Apple iPhone",
            usbPid: "12A8",
            serial: "00008160000C68DA1420000A",
            wpdFirmwareVersion: "26.0");

        Assert.AreEqual("iPhone", iphoneDuo.DeviceType);
        Assert.AreEqual("iPhone Duo", iphoneDuo.Generation);
        Assert.AreEqual("iphone/Standard/iphone-duo-2.png", AppleDeviceParser.ResolveIconRelativePath(iphoneDuo));

        var iphone15Pro = AppleDeviceParser.ParseHardwareInfo(
            sysInfoText: null,
            sysInfoExtendedXml: null,
            fallbackName: "Joseph's iPhone",
            fallbackModel: "Apple iPhone",
            usbPid: "12A8",
            serial: "00008130-001234567890001E",
            wpdFirmwareVersion: "18.1");

        Assert.AreEqual("iPhone", iphone15Pro.DeviceType);
        Assert.AreEqual("iPhone 15 Pro", iphone15Pro.Generation);
        Assert.AreEqual("iphone/Pro/iphone-15-pro-1.png", AppleDeviceParser.ResolveIconRelativePath(iphone15Pro));

        var iphone11 = AppleDeviceParser.ParseHardwareInfo(
            sysInfoText: null,
            sysInfoExtendedXml: null,
            fallbackName: "iPhone",
            fallbackModel: "Apple iPhone",
            usbPid: "12A8",
            serial: "C39ZN123N735",
            wpdFirmwareVersion: "17.5");

        Assert.AreEqual("iPhone", iphone11.DeviceType);
        Assert.AreEqual("iPhone 11", iphone11.Generation);
        Assert.AreEqual("Black", iphone11.Color);
        Assert.AreEqual("iphone/Standard/iphone-11-1.png", AppleDeviceParser.ResolveIconRelativePath(iphone11));
    }

    private static byte[] BuildDatabase(params byte[][] mhits)
    {
        var mhltHeaderSize = 12;
        var mhltBodyLen = 0;
        foreach (var m in mhits) mhltBodyLen += m.Length;

        var mhlt = new byte[mhltHeaderSize + mhltBodyLen];
        WriteTag(mhlt, 0, "mhlt");
        BinaryPrimitives.WriteUInt32LittleEndian(mhlt.AsSpan(4, 4), (uint)mhltHeaderSize);
        BinaryPrimitives.WriteUInt32LittleEndian(mhlt.AsSpan(8, 4), (uint)mhits.Length);
        var pos = mhltHeaderSize;
        foreach (var m in mhits)
        {
            m.CopyTo(mhlt, pos);
            pos += m.Length;
        }

        var mhsdHeaderSize = 16;
        var mhsd = new byte[mhsdHeaderSize + mhlt.Length];
        WriteTag(mhsd, 0, "mhsd");
        BinaryPrimitives.WriteUInt32LittleEndian(mhsd.AsSpan(4, 4), (uint)mhsdHeaderSize);
        BinaryPrimitives.WriteUInt32LittleEndian(mhsd.AsSpan(8, 4), (uint)mhsd.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(mhsd.AsSpan(12, 4), 1);
        mhlt.CopyTo(mhsd, mhsdHeaderSize);

        var mhbdHeaderSize = 16;
        var mhbd = new byte[mhbdHeaderSize + mhsd.Length];
        WriteTag(mhbd, 0, "mhbd");
        BinaryPrimitives.WriteUInt32LittleEndian(mhbd.AsSpan(4, 4), (uint)mhbdHeaderSize);
        BinaryPrimitives.WriteUInt32LittleEndian(mhbd.AsSpan(8, 4), (uint)mhbd.Length);
        mhsd.CopyTo(mhbd, mhbdHeaderSize);

        return mhbd;
    }

    private static byte[] BuildMhit(uint mediaType, uint lengthMs, uint trackNumber, params (uint Type, string Value)[] strings)
    {
        var mhods = new List<byte[]>(strings.Length);
        var mhodsLen = 0;
        foreach (var (type, value) in strings)
        {
            var mhod = BuildStringMhod(type, value);
            mhods.Add(mhod);
            mhodsLen += mhod.Length;
        }

        const int headerSize = 0xD8;
        var mhit = new byte[headerSize + mhodsLen];
        WriteTag(mhit, 0, "mhit");
        BinaryPrimitives.WriteUInt32LittleEndian(mhit.AsSpan(4, 4), headerSize);
        BinaryPrimitives.WriteUInt32LittleEndian(mhit.AsSpan(8, 4), (uint)mhit.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(mhit.AsSpan(12, 4), (uint)mhods.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(mhit.AsSpan(0x28, 4), lengthMs);
        BinaryPrimitives.WriteUInt32LittleEndian(mhit.AsSpan(0x2C, 4), trackNumber);
        BinaryPrimitives.WriteUInt32LittleEndian(mhit.AsSpan(0xD0, 4), mediaType);

        var pos = headerSize;
        foreach (var m in mhods)
        {
            m.CopyTo(mhit, pos);
            pos += m.Length;
        }

        return mhit;
    }

    private static byte[] BuildStringMhod(uint type, string value)
    {
        const int headerSize = 24;
        var textBytes = Encoding.Unicode.GetBytes(value);
        var mhod = new byte[headerSize + 16 + textBytes.Length];
        WriteTag(mhod, 0, "mhod");
        BinaryPrimitives.WriteUInt32LittleEndian(mhod.AsSpan(4, 4), headerSize);
        BinaryPrimitives.WriteUInt32LittleEndian(mhod.AsSpan(8, 4), (uint)mhod.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(mhod.AsSpan(12, 4), type);
        BinaryPrimitives.WriteUInt32LittleEndian(mhod.AsSpan(headerSize, 4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(mhod.AsSpan(headerSize + 4, 4), (uint)textBytes.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(mhod.AsSpan(headerSize + 8, 4), 1);
        textBytes.CopyTo(mhod, headerSize + 16);
        return mhod;
    }

    [TestMethod]
    public void ParseHardwareInfo_IpadProductTypes_ResolvesGenerationConnectivityColorAndIcon()
    {
        var ipadPro4Wifi = AppleDeviceParser.ParseHardwareInfo(
            sysInfoText: null,
            sysInfoExtendedXml: null,
            fallbackName: "Joseph's iPad",
            fallbackModel: "iPad",
            usbPid: "12AB",
            serial: "DMPC12345678",
            wpdFirmwareVersion: "18.3",
            wpdModelNumber: "iPad8,11",
            usbUdid: "00008027-0011223344556677",
            lockdownColor: "2",
            lockdownHardwareModel: "J420AP");

        Assert.AreEqual("iPad", ipadPro4Wifi.DeviceType);
        Assert.AreEqual("iPad Pro 12.9-inch (4th generation) (Wi-Fi)", ipadPro4Wifi.Generation);
        Assert.AreEqual("Silver", ipadPro4Wifi.Color);
        Assert.AreEqual("ipad/Pro/ipad-pro-12point9-2.png", AppleDeviceParser.ResolveIconRelativePath(ipadPro4Wifi));

        var ipadPro4Cell = AppleDeviceParser.ParseHardwareInfo(
            sysInfoText: null,
            sysInfoExtendedXml: null,
            fallbackName: "Joseph's iPad",
            fallbackModel: "iPad",
            wpdModelNumber: "iPad8,12",
            lockdownColor: "1");

        Assert.AreEqual("iPad Pro 12.9-inch (4th generation) (Wi-Fi + Cellular)", ipadPro4Cell.Generation);
        Assert.AreEqual("Space Gray", ipadPro4Cell.Color);
        Assert.AreEqual("ipad/Pro/ipad-pro-12point9-1.png", AppleDeviceParser.ResolveIconRelativePath(ipadPro4Cell));

        var ipadAir4 = AppleDeviceParser.ParseHardwareInfo(
            sysInfoText: null,
            sysInfoExtendedXml: null,
            fallbackName: "iPad Air",
            fallbackModel: "iPad",
            wpdModelNumber: "iPad13,1",
            lockdownColor: "5");

        Assert.AreEqual("iPad Air (4th generation) (Wi-Fi)", ipadAir4.Generation);
        Assert.AreEqual("Sky Blue", ipadAir4.Color);
        Assert.AreEqual("ipad/Air/ipad-air4-5.png", AppleDeviceParser.ResolveIconRelativePath(ipadAir4));
    }

    private static void WriteTag(byte[] buffer, int offset, string tag)
    {
        buffer[offset] = (byte)tag[0];
        buffer[offset + 1] = (byte)tag[1];
        buffer[offset + 2] = (byte)tag[2];
        buffer[offset + 3] = (byte)tag[3];
    }
}
