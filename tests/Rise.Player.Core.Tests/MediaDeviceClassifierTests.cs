using Microsoft.VisualStudio.TestTools.UnitTesting;
using Rise.DeviceSupport;

namespace Rise.Player.Core.Tests;

[TestClass]
public sealed class MediaDeviceClassifierTests
{
    [TestMethod]
    public void RejectsInternalFixedVolume()
    {
        var probe = new MediaDeviceProbe(
            Id: @"\\?\STORAGE#Volume#{1234-5678}#{6ac27878-a6fa-4155-ba85-f98f491d4f33}",
            Name: "Windows (C:)",
            Manufacturer: "NVMe",
            Model: "SSD",
            HardwareIds: [],
            CompatibleIds: []);

        Assert.IsFalse(MediaDeviceClassifier.IsMediaDevice(probe));
    }

    [TestMethod]
    public void RejectsGenericUsbFlashDrive()
    {
        var probe = new MediaDeviceProbe(
            Id: @"\\?\STORAGE#Volume#_??_USBSTOR#Disk&Ven_SanDisk&Prod_Cruzer#123#{6ac27878-a6fa-4155-ba85-f98f491d4f33}",
            Name: "SANDISK (E:)",
            Manufacturer: "SanDisk",
            Model: "Cruzer Blade",
            HardwareIds: [@"USBSTOR\DiskSanDisk_Cruzer"],
            CompatibleIds: [],
            IsMassStorage: true);

        Assert.IsFalse(MediaDeviceClassifier.IsMediaDevice(probe));
    }

    [TestMethod]
    public void DetectsAndClassifiesIpodMassStorageWithMarker()
    {
        var probe = new MediaDeviceProbe(
            Id: @"\\?\STORAGE#Volume#_??_USBSTOR#Disk&Ven_Apple&Prod_iPod#123#{6ac27878-a6fa-4155-ba85-f98f491d4f33}",
            Name: "IPOD (F:)",
            Manufacturer: "Apple",
            Model: "iPod",
            HardwareIds: [@"USBSTOR\DiskApple___iPod"],
            CompatibleIds: [],
            IsMassStorage: true,
            HasIpodControl: true);

        Assert.IsTrue(MediaDeviceClassifier.IsMediaDevice(probe));
        Assert.AreEqual(MediaDeviceKind.AppleDevice, MediaDeviceClassifier.Classify(probe));
    }

    [TestMethod]
    public void DetectsAndClassifiesZuneByHardwareId()
    {
        var probe = new MediaDeviceProbe(
            Id: @"\\?\USB#VID_045E&PID_0710#0001#{6ac27878-a6fa-4155-ba85-f98f491d4f33}",
            Name: "Zune HD",
            Manufacturer: "Microsoft",
            Model: "Zune",
            HardwareIds: [@"USB\VID_045E&PID_0710"],
            CompatibleIds: [@"USB\MS_COMP_MTP"],
            WpdDeviceType: 2);

        Assert.IsTrue(MediaDeviceClassifier.IsMediaDevice(probe));
        Assert.AreEqual(MediaDeviceKind.Zune, MediaDeviceClassifier.Classify(probe));
    }

    [TestMethod]
    public void DetectsAndClassifiesIphoneWithoutAppleDeviceSupport()
    {
        var probe = new MediaDeviceProbe(
            Id: @"\\?\USB#VID_05AC&PID_12A8#0001#{6ac27878-a6fa-4155-ba85-f98f491d4f33}",
            Name: "Apple iPhone",
            Manufacturer: "Apple Inc.",
            Model: "Apple iPhone",
            HardwareIds: [@"USB\VID_05AC&PID_12A8"],
            CompatibleIds: [@"USB\Class_06&SubClass_01"],
            WpdDeviceType: 1);

        Assert.IsTrue(MediaDeviceClassifier.IsMediaDevice(probe));
        Assert.AreEqual(MediaDeviceKind.AppleDevice, MediaDeviceClassifier.Classify(probe));
    }

    [TestMethod]
    public void DetectsAndClassifiesAndroidMtpPhone()
    {
        var probe = new MediaDeviceProbe(
            Id: @"\\?\USB#VID_04E8&PID_6860#R58M#{6ac27878-a6fa-4155-ba85-f98f491d4f33}",
            Name: "Galaxy S24",
            Manufacturer: "Samsung",
            Model: "SM-S921B",
            HardwareIds: [@"USB\VID_04E8&PID_6860"],
            CompatibleIds: [@"USB\MS_COMP_MTP"],
            WpdDeviceType: 3);

        Assert.IsTrue(MediaDeviceClassifier.IsMediaDevice(probe));
        Assert.AreEqual(MediaDeviceKind.AppleDevice, MediaDeviceClassifier.Classify(probe));
    }

    [TestMethod]
    public void FormatStorageSummary_FormatsFreeAndTotal()
    {
        const ulong gb = 1000UL * 1000 * 1000;
        var summary = MediaDeviceClassifier.FormatStorageSummary(119_770_000_000, 94_040_000_000);
        Assert.AreEqual("94.04 GB free of 119.77 GB", summary);
        Assert.AreEqual("128 GB", MediaDeviceClassifier.FormatStorageSummary(128 * gb, null));
    }
}
