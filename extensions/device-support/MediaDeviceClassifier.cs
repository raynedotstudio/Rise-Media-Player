using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Rise.DeviceSupport;

public enum MediaDeviceKind
{
    MediaPlayer,
    AppleDevice,
    Zune,
    Phone,
    Camera,
    AudioRecorder,
}

public sealed record MediaDeviceProbe(
    string Id,
    string Name,
    string Manufacturer,
    string Model,
    IReadOnlyList<string> HardwareIds,
    IReadOnlyList<string> CompatibleIds,
    uint? WpdDeviceType = null,
    bool IsMassStorage = false,
    bool HasIpodControl = false);

public sealed record MediaDeviceInfo(
    string Id,
    string Name,
    string Manufacturer,
    string Model,
    MediaDeviceKind Kind,
    string? RootPath = null,
    ulong? TotalBytes = null,
    ulong? FreeBytes = null,
    AppleDeviceHardwareInfo? Hardware = null,
    string? IconRelativePath = null);

/// <summary>
/// Classifies Windows Portable Devices (WPD/MTP/PTP) and USB mass-storage players so only genuine media devices are surfaced.
/// </summary>
public static class MediaDeviceClassifier
{
    private const uint WpdTypeCamera = 1;
    private const uint WpdTypeMediaPlayer = 2;
    private const uint WpdTypePhone = 3;
    private const uint WpdTypeVideo = 4;
    private const uint WpdTypeAudioRecorder = 6;

    private static readonly string[] ZuneHardwareMarkers =
    [
        "VID_045E&PID_0710",
        "VID_045E&PID_063E",
        "VID_045E&PID_063F",
        "VID_045E&PID_0640",
    ];

    private static readonly string[] AppleMarkers =
    [
        "ipod", "iphone", "ipad", "VID_05AC", "VEN_APPLE", "PROD_IPOD",
    ];

    private static readonly string[] MediaPlayerKeywords =
    [
        "ipod", "zune", "walkman", "sansa", "cowon", "fiio",
        "hidizs", "shanling", "astell", "hiby", "iriver", "archos",
        "mp3 player", "media player",
    ];

    private static readonly string[] PhoneKeywords =
    [
        "iphone", "ipad", "phone", "galaxy", "pixel", "xperia",
        "oneplus", "xiaomi", "redmi", "poco", "fairphone", "surface duo",
    ];

    public static bool IsMediaDevice(MediaDeviceProbe probe)
    {
        if (string.IsNullOrWhiteSpace(probe.Id)) return false;

        if (probe.HasIpodControl) return true;

        var isStorageVolume = probe.Id.Contains("STORAGE#Volume#", StringComparison.OrdinalIgnoreCase);
        var isUsbStor = probe.IsMassStorage || probe.Id.Contains("USBSTOR", StringComparison.OrdinalIgnoreCase);

        if (isStorageVolume && !isUsbStor) return false;

        if (probe.WpdDeviceType is WpdTypeMediaPlayer or WpdTypePhone or WpdTypeVideo or WpdTypeAudioRecorder)
            return true;

        if (ContainsAny(probe.HardwareIds, ZuneHardwareMarkers))
            return true;

        if (ContainsAny(probe.Name, MediaPlayerKeywords) || ContainsAny(probe.Model, MediaPlayerKeywords))
            return true;

        if (isUsbStor)
            return ContainsAny(probe.HardwareIds, ["VEN_APPLE", "PROD_IPOD", "ZUNE", "WALKMAN", "SANSA"]);

        if (probe.WpdDeviceType == WpdTypeCamera)
            return true;

        if (ContainsAny(probe.CompatibleIds, ["MS_COMP_MTP", "USB\\Class_06"]) ||
            ContainsAny(probe.HardwareIds, ["VID_05AC", "MTP"]))
            return true;

        if (ContainsAny(probe.Name, PhoneKeywords) || ContainsAny(probe.Model, PhoneKeywords))
            return true;

        return false;
    }

    public static MediaDeviceKind Classify(MediaDeviceProbe probe)
    {
        if (probe.HasIpodControl ||
            ContainsAny(probe.Name, AppleMarkers) ||
            ContainsAny(probe.Model, AppleMarkers) ||
            ContainsAny(probe.Manufacturer, ["Apple"]) ||
            ContainsAny(probe.HardwareIds, AppleMarkers))
            return MediaDeviceKind.AppleDevice;

        if (ContainsAny(probe.Name, ["zune"]) ||
            ContainsAny(probe.Model, ["zune"]) ||
            ContainsAny(probe.HardwareIds, ZuneHardwareMarkers))
            return MediaDeviceKind.Zune;

        if (probe.WpdDeviceType == WpdTypePhone ||
            ContainsAny(probe.Name, PhoneKeywords) ||
            ContainsAny(probe.Model, PhoneKeywords))
            return MediaDeviceKind.Phone;

        if (probe.WpdDeviceType == WpdTypeAudioRecorder)
            return MediaDeviceKind.AudioRecorder;

        if (probe.WpdDeviceType == WpdTypeCamera)
            return MediaDeviceKind.Camera;

        return MediaDeviceKind.MediaPlayer;
    }

    public static string FormatStorageSummary(ulong? totalBytes, ulong? freeBytes)
    {
        if (totalBytes is null or 0) return string.Empty;
        var total = FormatBytes(totalBytes.Value);
        if (freeBytes is null) return total;
        return $"{FormatBytes(freeBytes.Value)} free of {total}";
    }

    public static string FormatBytes(ulong bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1000 && unit < units.Length - 1)
        {
            value /= 1000;
            unit++;
        }

        return unit == 0
            ? $"{bytes} B"
            : $"{value.ToString("0.##", CultureInfo.CurrentCulture)} {units[unit]}";
    }

    private static bool ContainsAny(string? text, string[] needles)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        return needles.Any(n => text.Contains(n, StringComparison.OrdinalIgnoreCase));
    }

    private static bool ContainsAny(IReadOnlyList<string> values, string[] needles)
    {
        for (var i = 0; i < values.Count; i++)
        {
            if (ContainsAny(values[i], needles)) return true;
        }
        return false;
    }
}
