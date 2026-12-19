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
    IReadOnlyList<AppleDeviceAppItem> Apps,
    byte[]? WallpaperPng = null);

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
            var normalizedUdid = NormalizeUdid(udid);
            if ((string.IsNullOrEmpty(normalizedUdid) || idevice_new(out device, normalizedUdid) != 0 || device == IntPtr.Zero) &&
                (idevice_new(out device, null) != 0 || device == IntPtr.Zero))
            {
                return new AppleIosTelemetry(null, null, Array.Empty<AppleDeviceAppItem>());
            }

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
            var iosMajor = ReadIosMajorVersion(lockdown);

            lockdownd_client_free(lockdown);
            lockdown = IntPtr.Zero;

            (IReadOnlyList<AppleDeviceAppItem> Apps, long StaticBytes, long DynamicBytes) appResult = (Array.Empty<AppleDeviceAppItem>(), 0, 0);
            (long AudioBytes, long VideoBytes, long PhotoBytes) afcResult = (0, 0, 0);
            byte[]? wallpaperPng = null;

            System.Threading.Tasks.Parallel.Invoke(
                () => appResult = ReadInstalledApps(device),
                () => afcResult = ReadAfcMediaUsageOnNewConnection(normalizedUdid),
                () => { if (iosMajor is null or < 16) wallpaperPng = ReadWallpaperPngOnNewConnection(normalizedUdid); });

            var (apps, appStaticBytes, appDynamicBytes) = appResult;
            var (afcAudio, afcVideo, afcPhotos) = afcResult;
            if (diskUsage is not null)
            {
                var totalUsed = Math.Max(0, diskUsage.TotalBytes - diskUsage.FreeBytes);
                var audioTotal = afcAudio > 0 ? afcAudio : diskUsage.AudioBytes;
                var videoTotal = afcVideo > 0 ? afcVideo : diskUsage.VideoBytes;
                var photoTotal = afcPhotos > 0 ? afcPhotos : diskUsage.PhotoBytes;
                var appsTotal = appStaticBytes > 0 ? appStaticBytes : diskUsage.AppBytes;
                var maxDocs = Math.Max(0, totalUsed - audioTotal - videoTotal - photoTotal - appsTotal);
                var docsTotal = appDynamicBytes > 0
                    ? Math.Min(appDynamicBytes, maxDocs)
                    : Math.Max(0, maxDocs - diskUsage.OtherBytes);
                var otherTotal = Math.Max(0, totalUsed - audioTotal - videoTotal - photoTotal - appsTotal - docsTotal);
                diskUsage = diskUsage with
                {
                    AudioBytes = audioTotal,
                    VideoBytes = videoTotal,
                    PhotoBytes = photoTotal,
                    AppBytes = appsTotal,
                    DocumentsBytes = docsTotal,
                    OtherBytes = otherTotal,
                };
            }
            return new AppleIosTelemetry(diskUsage, battery, apps, wallpaperPng);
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

    public static (ulong? TotalBytes, ulong? FreeBytes) TryQueryDiskCapacity(string? udid)
    {
        if (!LibrariesReady) return (null, null);
        IntPtr device = IntPtr.Zero;
        IntPtr lockdown = IntPtr.Zero;
        try
        {
            var normalizedUdid = NormalizeUdid(udid);
            if ((string.IsNullOrEmpty(normalizedUdid) || idevice_new(out device, normalizedUdid) != 0 || device == IntPtr.Zero) &&
                (idevice_new(out device, null) != 0 || device == IntPtr.Zero))
            {
                return (null, null);
            }

            if (lockdownd_client_new_with_handshake(device, out lockdown, "RiseMediaPlayer") != 0 || lockdown == IntPtr.Zero)
                return (null, null);

            var disk = ReadDiskUsage(lockdown);
            return disk is not null
                ? ((ulong)Math.Max(0, disk.TotalBytes), (ulong)Math.Max(0, disk.FreeBytes))
                : (null, null);
        }
        catch
        {
            return (null, null);
        }
        finally
        {
            if (lockdown != IntPtr.Zero) lockdownd_client_free(lockdown);
            if (device != IntPtr.Zero) idevice_free(device);
        }
    }

    public static bool RenameDevice(string? udid, string newName)
    {
        if (!LibrariesReady || string.IsNullOrWhiteSpace(newName)) return false;
        IntPtr device = IntPtr.Zero;
        IntPtr lockdown = IntPtr.Zero;
        IntPtr namePlist = IntPtr.Zero;
        try
        {
            var normalizedUdid = NormalizeUdid(udid);
            if ((string.IsNullOrEmpty(normalizedUdid) || idevice_new(out device, normalizedUdid) != 0 || device == IntPtr.Zero) &&
                (idevice_new(out device, null) != 0 || device == IntPtr.Zero))
            {
                return false;
            }

            if (lockdownd_client_new_with_handshake(device, out lockdown, "RiseMediaPlayer") != 0 || lockdown == IntPtr.Zero)
                return false;

            namePlist = plist_new_string(newName.Trim());
            if (namePlist == IntPtr.Zero) return false;
            var rc = lockdownd_set_value(lockdown, null, "DeviceName", namePlist);
            namePlist = IntPtr.Zero; // lockdownd_set_value takes ownership and frees the plist
            return rc == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (namePlist != IntPtr.Zero) plist_free(namePlist);
            if (lockdown != IntPtr.Zero) lockdownd_client_free(lockdown);
            if (device != IntPtr.Zero) idevice_free(device);
        }
    }

    private static int? ReadIosMajorVersion(IntPtr lockdown)
    {
        if (lockdownd_get_value(lockdown, null, "ProductVersion", out var plist) != 0 || plist == IntPtr.Zero)
            return null;
        try
        {
            var xml = PlistToXmlString(plist);
            if (string.IsNullOrWhiteSpace(xml)) return null;
            using var reader = XmlReader.Create(new StringReader(xml), PlistReaderSettings);
            var doc = XDocument.Load(reader);
            var raw = doc.Root?.Element("string")?.Value?.Trim();
            if (string.IsNullOrEmpty(raw)) return null;
            var dot = raw.IndexOf('.');
            var part = dot > 0 ? raw[..dot] : raw;
            return int.TryParse(part, out var major) ? major : null;
        }
        catch { return null; }
        finally { plist_free(plist); }
    }

    private static byte[]? ReadWallpaperPngOnNewConnection(string? normalizedUdid)
    {
        IntPtr dev = IntPtr.Zero;
        try
        {
            if ((string.IsNullOrEmpty(normalizedUdid) || idevice_new(out dev, normalizedUdid) != 0 || dev == IntPtr.Zero) &&
                (idevice_new(out dev, null) != 0 || dev == IntPtr.Zero))
                return null;
            return ReadWallpaperPng(dev);
        }
        catch { return null; }
        finally { if (dev != IntPtr.Zero) idevice_free(dev); }
    }

    private static (long AudioBytes, long VideoBytes, long PhotoBytes) ReadAfcMediaUsageOnNewConnection(string? normalizedUdid)
    {
        IntPtr dev = IntPtr.Zero;
        try
        {
            if ((string.IsNullOrEmpty(normalizedUdid) || idevice_new(out dev, normalizedUdid) != 0 || dev == IntPtr.Zero) &&
                (idevice_new(out dev, null) != 0 || dev == IntPtr.Zero))
                return (0, 0, 0);
            return ReadAfcMediaUsage(dev);
        }
        catch { return (0, 0, 0); }
        finally { if (dev != IntPtr.Zero) idevice_free(dev); }
    }

    private static byte[]? ReadWallpaperPng(IntPtr device)
    {
        IntPtr sb = IntPtr.Zero;
        IntPtr pngPtr = IntPtr.Zero;
        try
        {
            if (sbservices_client_start_service(device, out sb, "RiseMediaPlayer") != 0 || sb == IntPtr.Zero)
                return null;

            if (sbservices_get_home_screen_wallpaper_pngdata(sb, out pngPtr, out var pngSize) != 0 ||
                pngPtr == IntPtr.Zero || pngSize == 0 || pngSize > 32 * 1024 * 1024)
            {
                return null;
            }

            var bytes = new byte[(int)pngSize];
            Marshal.Copy(pngPtr, bytes, 0, bytes.Length);
            return bytes;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (pngPtr != IntPtr.Zero) plist_mem_free(pngPtr);
            if (sb != IntPtr.Zero) sbservices_client_free(sb);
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
            var amountRestoreAvail = GetLong(dict, "AmountRestoreAvailable");
            var amountDataAvail = GetLong(dict, "AmountDataAvailable");
            var totalDataAvail = GetLong(dict, "TotalDataAvailable");
            var totalSys = GetLong(dict, "TotalSystemCapacity");
            var sysAvail = GetLong(dict, "TotalSystemAvailable");

            var total = (totalData > 0 && totalSys > 0) ? (totalData + totalSys)
                : totalDisk > 0 ? totalDisk
                : totalData;
            if (total <= 0) return null;

            var free = amountRestoreAvail > 0 ? amountRestoreAvail
                : amountDataAvail > 0 ? amountDataAvail
                : totalDataAvail;
            var apps = GetLong(dict, "MobileApplicationUsage");
            var photos = GetLong(dict, "PhotoUsage");
            var audio = GetLong(dict, "AudioUsage");
            var video = GetLong(dict, "VideoUsage");
            if (audio == 0 && video == 0)
                audio = GetLong(dict, "MediaUsage");

            var usedData = Math.Max(0, totalData - free);
            var knownMedia = audio + video + photos + apps;
            var docs = Math.Max(0, usedData - knownMedia);
            var other = totalSys > 0 ? Math.Max(0, totalSys - sysAvail) : Math.Max(0, total - totalData);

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

    private static (IReadOnlyList<AppleDeviceAppItem> Apps, long StaticBytes, long DynamicBytes) ReadInstalledApps(IntPtr device)
    {
        var apps = new List<AppleDeviceAppItem>();
        long staticTotal = 0;
        long dynamicTotal = 0;
        IntPtr instproxy = IntPtr.Zero;
        IntPtr opts = IntPtr.Zero;
        IntPtr result = IntPtr.Zero;

        try
        {
            if (instproxy_client_start_service(device, out instproxy, "RiseMediaPlayer") != 0 || instproxy == IntPtr.Zero)
                return (apps, 0, 0);

            opts = plist_new_dict();
            plist_dict_set_item(opts, "ApplicationType", plist_new_string("User"));
            var attrs = plist_new_array();
            foreach (var attr in new[] { "CFBundleIdentifier", "CFBundleDisplayName", "CFBundleName", "CFBundleShortVersionString", "CFBundleVersion", "StaticDiskUsage", "DynamicDiskUsage" })
                plist_array_append_item(attrs, plist_new_string(attr));
            plist_dict_set_item(opts, "ReturnAttributes", attrs);

            if (instproxy_browse(instproxy, opts, out result) != 0 || result == IntPtr.Zero)
                return (apps, 0, 0);

            var xml = PlistToXmlString(result);
            if (string.IsNullOrWhiteSpace(xml))
                return (apps, 0, 0);

            using var reader = XmlReader.Create(new StringReader(xml), PlistReaderSettings);
            var doc = XDocument.Load(reader);
            var array = doc.Root?.Element("array");
            if (array is null) return (apps, 0, 0);

            foreach (var appDict in array.Elements("dict"))
            {
                var flat = ReadDictFlat(appDict);
                staticTotal += GetLong(flat, "StaticDiskUsage");
                dynamicTotal += GetLong(flat, "DynamicDiskUsage");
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

        return (apps, staticTotal, dynamicTotal);
    }

    private static (long AudioBytes, long VideoBytes, long PhotoBytes) ReadAfcMediaUsage(IntPtr device)
    {
        IntPtr afc = IntPtr.Zero;
        long audio = 0, video = 0, photos = 0;

        try
        {
            if (afc_client_start_service(device, out afc, "RiseMediaPlayer") != 0 || afc == IntPtr.Zero)
                return (0, 0, 0);

            WalkAfcDirectory(afc, "/iTunes_Control/Music", ref audio, ref video, ref photos, isMusicDir: true);
            WalkAfcDirectory(afc, "/Recordings", ref audio, ref video, ref photos, isMusicDir: true);
            WalkAfcDirectory(afc, "/Podcasts", ref audio, ref video, ref photos, isMusicDir: true);
        }
        catch { }
        finally
        {
            if (afc != IntPtr.Zero) afc_client_free(afc);
        }

        return (audio, video, photos);
    }

    private static void WalkAfcDirectory(IntPtr afc, string path, ref long audio, ref long video, ref long photos, bool isMusicDir)
    {
        if (afc_read_directory(afc, path, out var listPtr) != 0 || listPtr == IntPtr.Zero)
            return;

        try
        {
            for (var idx = 0; ; idx++)
            {
                var entryPtr = Marshal.ReadIntPtr(listPtr, idx * IntPtr.Size);
                if (entryPtr == IntPtr.Zero) break;

                var name = Marshal.PtrToStringUTF8(entryPtr);
                if (string.IsNullOrEmpty(name) || name is "." or "..") continue;

                var fullPath = $"{path}/{name}";
                if (afc_get_file_info(afc, fullPath, out var infoPtr) != 0 || infoPtr == IntPtr.Zero)
                    continue;

                var isDir = false;
                long size = 0;
                try
                {
                    for (var j = 0; ; j += 2)
                    {
                        var keyPtr = Marshal.ReadIntPtr(infoPtr, j * IntPtr.Size);
                        if (keyPtr == IntPtr.Zero) break;
                        var valPtr = Marshal.ReadIntPtr(infoPtr, (j + 1) * IntPtr.Size);
                        var key = Marshal.PtrToStringUTF8(keyPtr);
                        var val = valPtr != IntPtr.Zero ? Marshal.PtrToStringUTF8(valPtr) : null;
                        if (key == "st_ifmt" && val == "S_IFDIR") isDir = true;
                        else if (key == "st_size" && long.TryParse(val, out var s)) size = s;
                    }
                }
                finally
                {
                    afc_dictionary_free(infoPtr);
                }

                if (isDir)
                {
                    WalkAfcDirectory(afc, fullPath, ref audio, ref video, ref photos, isMusicDir);
                }
                else if (size > 0)
                {
                    var ext = Path.GetExtension(name);
                    if (isMusicDir)
                    {
                        if (ext.Equals(".mp4", StringComparison.OrdinalIgnoreCase) || ext.Equals(".m4v", StringComparison.OrdinalIgnoreCase) || ext.Equals(".mov", StringComparison.OrdinalIgnoreCase))
                            video += size;
                        else
                            audio += size;
                    }
                    else if (ext.Equals(".mov", StringComparison.OrdinalIgnoreCase) || ext.Equals(".mp4", StringComparison.OrdinalIgnoreCase) || ext.Equals(".m4v", StringComparison.OrdinalIgnoreCase))
                    {
                        video += size;
                    }
                    else if (ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                             ext.Equals(".heic", StringComparison.OrdinalIgnoreCase) || ext.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
                             ext.Equals(".gif", StringComparison.OrdinalIgnoreCase) || ext.Equals(".dng", StringComparison.OrdinalIgnoreCase) ||
                             ext.Equals(".aae", StringComparison.OrdinalIgnoreCase))
                    {
                        photos += size;
                    }
                }
            }
        }
        finally
        {
            afc_dictionary_free(listPtr);
        }
    }

    private static string? NormalizeUdid(string? udid)
    {
        if (string.IsNullOrWhiteSpace(udid)) return null;
        var clean = udid.Trim();
        if (!clean.Contains('-') && clean.Length == 24)
            return $"{clean[..8]}-{clean[8..]}";
        return clean;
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
    private static extern int lockdownd_set_value(IntPtr client, [MarshalAs(UnmanagedType.LPUTF8Str)] string? domain, [MarshalAs(UnmanagedType.LPUTF8Str)] string key, IntPtr value);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sbservices_client_start_service(IntPtr device, out IntPtr client, [MarshalAs(UnmanagedType.LPUTF8Str)] string label);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sbservices_client_free(IntPtr client);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sbservices_get_home_screen_wallpaper_pngdata(IntPtr client, out IntPtr pngdata, out ulong pngsize);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int lockdownd_client_free(IntPtr client);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int instproxy_client_start_service(IntPtr device, out IntPtr client, [MarshalAs(UnmanagedType.LPUTF8Str)] string label);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int instproxy_browse(IntPtr client, IntPtr client_options, out IntPtr result);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int instproxy_client_free(IntPtr client);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int afc_client_start_service(IntPtr device, out IntPtr client, [MarshalAs(UnmanagedType.LPUTF8Str)] string label);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int afc_client_free(IntPtr client);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int afc_read_directory(IntPtr client, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, out IntPtr dir_list);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int afc_get_file_info(IntPtr client, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, out IntPtr info_list);

    [DllImport("libimobiledevice-1.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int afc_dictionary_free(IntPtr dictionary);

    [DllImport("libplist-2.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern void plist_to_xml(IntPtr plist, out IntPtr plist_xml, out uint length);

    [DllImport("libplist-2.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern void plist_mem_free(IntPtr ptr);

    [DllImport("libplist-2.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern void plist_free(IntPtr plist);

    [DllImport("libplist-2.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr plist_new_dict();

    [DllImport("libplist-2.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr plist_new_array();

    [DllImport("libplist-2.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern void plist_array_append_item(IntPtr array, IntPtr item);

    [DllImport("libplist-2.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr plist_new_string([MarshalAs(UnmanagedType.LPUTF8Str)] string val);

    [DllImport("libplist-2.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern void plist_dict_set_item(IntPtr dict, [MarshalAs(UnmanagedType.LPUTF8Str)] string key, IntPtr item);
}
