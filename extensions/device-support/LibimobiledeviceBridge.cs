using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Rise.DeviceSupport;

internal sealed record AppleIosDiskUsage(
    long TotalBytes,
    long FreeBytes,
    long AudioBytes,
    long VideoBytes,
    long PhotoBytes,
    long AppBytes,
    long DocumentsBytes,
    long OtherBytes);

internal sealed record AppleIosBatteryInfo(
    int LevelPercent,
    bool IsCharging,
    bool ExternalConnected);

internal sealed record AppleIosTelemetry(
    AppleIosDiskUsage? DiskUsage,
    AppleIosBatteryInfo? Battery,
    IReadOnlyList<AppleDeviceAppItem> Apps);

/// <summary>
/// Queries paired iOS/iPadOS telemetry (disk usage breakdown, battery/charging, and installed apps)
/// using the bundled libimobiledevice-1.0.dll and libplist-2.0.dll libraries.
/// </summary>
internal static class LibimobiledeviceBridge
{
    private const uint LoadWithAlteredSearchPath = 0x00000008;
    private static readonly XmlReaderSettings PlistReaderSettings = new() { DtdProcessing = DtdProcessing.Ignore };
    private static readonly bool LibrariesReady = InitializeNativeLibraries();

    private static bool InitializeNativeLibraries()
    {
        try
        {
            var asmDir = Path.GetDirectoryName(typeof(LibimobiledeviceBridge).Assembly.Location);
            if (string.IsNullOrEmpty(asmDir)) return false;

            var imobilePath = Path.Combine(asmDir, "libimobiledevice-1.0.dll");
            var plistPath = Path.Combine(asmDir, "libplist-2.0.dll");
            if (!File.Exists(imobilePath) || !File.Exists(plistPath))
                return false;

            var hPlist = LoadLibraryExW(plistPath, IntPtr.Zero, LoadWithAlteredSearchPath);
            var hImobile = LoadLibraryExW(imobilePath, IntPtr.Zero, LoadWithAlteredSearchPath);
            if (hPlist == IntPtr.Zero || hImobile == IntPtr.Zero)
                return false;

            NativeLibrary.SetDllImportResolver(typeof(LibimobiledeviceBridge).Assembly, (name, _, _) =>
            {
                if (name == "libimobiledevice-1.0") return hImobile;
                if (name == "libplist-2.0") return hPlist;
                return IntPtr.Zero;
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static AppleIosTelemetry QueryTelemetry(string? udid)
    {
        if (!LibrariesReady)
            return new AppleIosTelemetry(null, null, Array.Empty<AppleDeviceAppItem>());

        IntPtr device = IntPtr.Zero;
        IntPtr lockdown = IntPtr.Zero;
        try
        {
            if (idevice_new(out device, string.IsNullOrWhiteSpace(udid) ? null : udid.Trim()) != 0 || device == IntPtr.Zero)
                return new AppleIosTelemetry(null, null, Array.Empty<AppleDeviceAppItem>());

            if (lockdownd_client_new_with_handshake(device, out lockdown, "RiseMediaPlayer") != 0 || lockdown == IntPtr.Zero)
            {
                if (lockdownd_client_new(device, out var plainClient, "RiseMediaPlayer") == 0 && plainClient != IntPtr.Zero)
                {
                    lockdownd_pair(plainClient, IntPtr.Zero);
                    lockdownd_client_free(plainClient);
                    if (lockdownd_client_new_with_handshake(device, out lockdown, "RiseMediaPlayer") != 0 || lockdown == IntPtr.Zero)
                        return new AppleIosTelemetry(null, null, Array.Empty<AppleDeviceAppItem>());
                }
                else
                {
                    return new AppleIosTelemetry(null, null, Array.Empty<AppleDeviceAppItem>());
                }
            }

            var diskUsage = ReadDiskUsage(lockdown);
            var battery = ReadBattery(lockdown);

            lockdownd_client_free(lockdown);
            lockdown = IntPtr.Zero;

            var apps = ReadInstalledApps(device);
            return new AppleIosTelemetry(diskUsage, battery, apps);
        }
        catch
        {
            return new AppleIosTelemetry(null, null, Array.Empty<AppleDeviceAppItem>());
        }
        finally
        {
            if (lockdown != IntPtr.Zero) lockdownd_client_free(lockdown);
            if (device != IntPtr.Zero) idevice_free(device);
        }
    }

    private static AppleIosDiskUsage? ReadDiskUsage(IntPtr lockdown)
    {
        if (lockdownd_get_value(lockdown, "com.apple.disk_usage", null, out var plist) != 0 || plist == IntPtr.Zero)
            return null;

        try
        {
            var dict = PlistToFlatDict(plist);
            if (dict.Count == 0) return null;

            var totalDisk = GetLong(dict, "TotalDiskCapacity");
            var totalData = GetLong(dict, "TotalDataCapacity");
            var dataAvail = GetLong(dict, "TotalDataAvailable");
            var totalSys = GetLong(dict, "TotalSystemCapacity");
            var sysAvail = GetLong(dict, "TotalSystemAvailable");

            var total = totalDisk > 0 ? totalDisk : (totalData + totalSys);
            if (total <= 0) return null;

            var free = dataAvail;
            var apps = GetLong(dict, "MobileApplicationUsage");
            var photos = GetLong(dict, "PhotoUsage");
            var audio = GetLong(dict, "AudioUsage");
            var video = GetLong(dict, "VideoUsage");
            if (audio == 0 && video == 0)
                audio = GetLong(dict, "MediaUsage");

            var usedData = Math.Max(0, totalData - dataAvail);
            var knownMedia = audio + video + photos + apps;
            var docs = Math.Max(0, usedData - knownMedia);
            var other = totalDisk > 0
                ? Math.Max(0, totalDisk - totalData)
                : Math.Max(0, totalSys - sysAvail);

            return new AppleIosDiskUsage(total, free, audio, video, photos, apps, docs, other);
        }
        finally
        {
            plist_free(plist);
        }
    }

    private static AppleIosBatteryInfo? ReadBattery(IntPtr lockdown)
    {
        if (lockdownd_get_value(lockdown, "com.apple.mobile.battery", null, out var plist) != 0 || plist == IntPtr.Zero)
            return null;

        try
        {
            var dict = PlistToFlatDict(plist);
            if (!dict.TryGetValue("BatteryCurrentCapacity", out var capStr) || !int.TryParse(capStr, out var level))
                return null;

            var isCharging = dict.TryGetValue("BatteryIsCharging", out var chStr) && chStr.Equals("true", StringComparison.OrdinalIgnoreCase);
            var extConnected = dict.TryGetValue("ExternalConnected", out var extStr) && extStr.Equals("true", StringComparison.OrdinalIgnoreCase);
            return new AppleIosBatteryInfo(Math.Clamp(level, 0, 100), isCharging, extConnected);
        }
        finally
        {
            plist_free(plist);
        }
    }

    private static IReadOnlyList<AppleDeviceAppItem> ReadInstalledApps(IntPtr device)
    {
        var apps = new List<AppleDeviceAppItem>();
        IntPtr instproxy = IntPtr.Zero;
        IntPtr opts = IntPtr.Zero;
        IntPtr result = IntPtr.Zero;

        try
        {
            if (instproxy_client_start_service(device, out instproxy, "RiseMediaPlayer") != 0 || instproxy == IntPtr.Zero)
                return apps;

            opts = plist_new_dict();
            plist_dict_set_item(opts, "ApplicationType", plist_new_string("User"));

            if (instproxy_browse(instproxy, opts, out result) != 0 || result == IntPtr.Zero)
                return apps;

            var xml = PlistToXmlString(result);
            if (string.IsNullOrWhiteSpace(xml))
                return apps;

            using var reader = XmlReader.Create(new StringReader(xml), PlistReaderSettings);
            var doc = XDocument.Load(reader);
            var array = doc.Root?.Element("array");
            if (array is null) return apps;

            foreach (var appDict in array.Elements("dict"))
            {
                var flat = ReadDictFlat(appDict);
                var bundleId = flat.TryGetValue("CFBundleIdentifier", out var bid) ? bid : string.Empty;
                var name = flat.TryGetValue("CFBundleDisplayName", out var dn) && !string.IsNullOrWhiteSpace(dn) ? dn
                    : flat.TryGetValue("CFBundleName", out var bn) && !string.IsNullOrWhiteSpace(bn) ? bn
                    : bundleId;
                var version = flat.TryGetValue("CFBundleShortVersionString", out var sv) && !string.IsNullOrWhiteSpace(sv) ? sv
                    : flat.TryGetValue("CFBundleVersion", out var bv) ? bv
                    : string.Empty;

                if (!string.IsNullOrWhiteSpace(name))
                    apps.Add(new AppleDeviceAppItem(name, bundleId, version));
            }

            apps.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        }
        catch { }
        finally
        {
            if (result != IntPtr.Zero) plist_free(result);
            if (opts != IntPtr.Zero) plist_free(opts);
            if (instproxy != IntPtr.Zero) instproxy_client_free(instproxy);
        }

        return apps;
    }

    private static Dictionary<string, string> PlistToFlatDict(IntPtr plist)
    {
        var xml = PlistToXmlString(plist);
        if (string.IsNullOrWhiteSpace(xml)) return new();
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), PlistReaderSettings);
            var doc = XDocument.Load(reader);
            var dict = doc.Root?.Element("dict");
            return dict is null ? new() : ReadDictFlat(dict);
        }
        catch { return new(); }
    }

    private static string PlistToXmlString(IntPtr plist)
    {
        plist_to_xml(plist, out var xmlPtr, out var len);
        if (xmlPtr == IntPtr.Zero || len == 0) return string.Empty;
        try
        {
            var bytes = new byte[len];
            Marshal.Copy(xmlPtr, bytes, 0, (int)len);
            return Encoding.UTF8.GetString(bytes);
        }
        finally
        {
            plist_mem_free(xmlPtr);
        }
    }

    private static Dictionary<string, string> ReadDictFlat(XElement dict)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? pendingKey = null;
        foreach (var el in dict.Elements())
        {
            if (el.Name == "key")
            {
                pendingKey = el.Value.Trim();
            }
            else if (pendingKey is not null)
            {
                if (el.Name is { LocalName: "string" or "integer" })
                    result[pendingKey] = el.Value.Trim();
                else if (el.Name.LocalName is "true" or "false")
                    result[pendingKey] = el.Name.LocalName;
                pendingKey = null;
            }
        }
        return result;
    }

    private static long GetLong(Dictionary<string, string> dict, string key) =>
        dict.TryGetValue(key, out var raw) && long.TryParse(raw, out var val) ? Math.Max(0, val) : 0;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryExW(string lpLibFileName, IntPtr hFile, uint dwFlags);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int idevice_new(out IntPtr device, [MarshalAs(UnmanagedType.LPUTF8Str)] string? udid);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int idevice_free(IntPtr device);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int lockdownd_client_new(IntPtr device, out IntPtr client, [MarshalAs(UnmanagedType.LPUTF8Str)] string label);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int lockdownd_client_new_with_handshake(IntPtr device, out IntPtr client, [MarshalAs(UnmanagedType.LPUTF8Str)] string label);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int lockdownd_pair(IntPtr client, IntPtr pair_record);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int lockdownd_get_value(IntPtr client, [MarshalAs(UnmanagedType.LPUTF8Str)] string? domain, [MarshalAs(UnmanagedType.LPUTF8Str)] string? key, out IntPtr value);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int lockdownd_client_free(IntPtr client);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int instproxy_client_start_service(IntPtr device, out IntPtr client, [MarshalAs(UnmanagedType.LPUTF8Str)] string label);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int instproxy_browse(IntPtr client, IntPtr client_options, out IntPtr result);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int instproxy_client_free(IntPtr client);

    [DllImport("libplist-2.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern void plist_to_xml(IntPtr plist, out IntPtr plist_xml, out uint length);

    [DllImport("libplist-2.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern void plist_mem_free(IntPtr ptr);

    [DllImport("libplist-2.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern void plist_free(IntPtr plist);

    [DllImport("libplist-2.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr plist_new_dict();

    [DllImport("libplist-2.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr plist_new_string([MarshalAs(UnmanagedType.LPUTF8Str)] string val);

    [DllImport("libplist-2.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern void plist_dict_set_item(IntPtr dict, [MarshalAs(UnmanagedType.LPUTF8Str)] string key, IntPtr item);
}
