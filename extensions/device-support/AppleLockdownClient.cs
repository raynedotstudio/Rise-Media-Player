using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace Rise.DeviceSupport;

internal sealed record LockdownDeviceInfo(
    string DeviceName,
    string DeviceClass,
    string ProductType,
    string ProductVersion,
    string BuildVersion,
    string DeviceColor,
    string DeviceEnclosureColor,
    string HardwareModel,
    string SerialNumber,
    string ModelNumber,
    string UniqueDeviceId);

/// <summary>
/// Queries unencrypted basic device metadata from Apple's lockdownd over local usbmuxd (127.0.0.1:27015) when available.
/// </summary>
internal static class AppleLockdownClient
{
    private const string MuxHost = "127.0.0.1";
    private const int MuxPort = 27015;
    private const int LockdownPortNetworkOrder = 32498; // htons(62078)
    private const int ConnectTimeoutMs = 1000;
    private static readonly XmlReaderSettings PlistReaderSettings = new() { DtdProcessing = DtdProcessing.Ignore };

    public static async Task<LockdownDeviceInfo?> TryQueryByUdidAsync(string? udid)
    {
        try
        {
            var deviceId = await FindMuxDeviceIdAsync(udid).ConfigureAwait(false);
            if (deviceId is null) return null;

            using var client = new TcpClient();
            using var cts = new System.Threading.CancellationTokenSource(ConnectTimeoutMs);
            await client.ConnectAsync(MuxHost, MuxPort, cts.Token).ConfigureAwait(false);
            client.ReceiveTimeout = 1500;
            client.SendTimeout = 1500;

            using var stream = client.GetStream();
            var connectXml = $"<plist version=\"1.0\"><dict><key>MessageType</key><string>Connect</string><key>DeviceID</key><integer>{deviceId.Value}</integer><key>PortNumber</key><integer>{LockdownPortNetworkOrder}</integer></dict></plist>";
            SendMux(stream, 2, connectXml);
            var connResp = ParsePlistDict(ReadMux(stream));
            if (connResp.TryGetValue("Number", out var num) && num != "0")
                return null;

            var respXml = SendLockdownRequest(stream, "<plist version=\"1.0\"><dict><key>Request</key><string>GetValue</string></dict></plist>");
            if (string.IsNullOrEmpty(respXml)) return null;
            var values = ParseLockdownValueDict(respXml);

            var enclosureColor = Get(values, "DeviceEnclosureColor");
            if (string.IsNullOrEmpty(enclosureColor))
            {
                var colorXml = SendLockdownRequest(stream, "<plist version=\"1.0\"><dict><key>Request</key><string>GetValue</string><key>Key</key><string>DeviceEnclosureColor</string></dict></plist>");
                if (!string.IsNullOrEmpty(colorXml))
                    enclosureColor = ParseLockdownScalarValue(colorXml);
            }

            return new LockdownDeviceInfo(
                DeviceName: Get(values, "DeviceName"),
                DeviceClass: Get(values, "DeviceClass"),
                ProductType: Get(values, "ProductType"),
                ProductVersion: Get(values, "ProductVersion"),
                BuildVersion: Get(values, "BuildVersion"),
                DeviceColor: Get(values, "DeviceColor"),
                DeviceEnclosureColor: enclosureColor,
                HardwareModel: Get(values, "HardwareModel"),
                SerialNumber: Get(values, "SerialNumber"),
                ModelNumber: Get(values, "ModelNumber"),
                UniqueDeviceId: Get(values, "UniqueDeviceID"));
        }
        catch
        {
            return null;
        }
    }

    private static string? SendLockdownRequest(NetworkStream stream, string requestXml)
    {
        var reqBytes = Encoding.UTF8.GetBytes(requestXml);
        var lenBytes = BitConverter.GetBytes(reqBytes.Length);
        if (BitConverter.IsLittleEndian) Array.Reverse(lenBytes);
        stream.Write(lenBytes, 0, 4);
        stream.Write(reqBytes, 0, reqBytes.Length);

        var respLenBytes = new byte[4];
        ReadExact(stream, respLenBytes, 4);
        if (BitConverter.IsLittleEndian) Array.Reverse(respLenBytes);
        var respLen = BitConverter.ToInt32(respLenBytes, 0);
        if (respLen <= 0 || respLen > 256 * 1024) return null;

        var respBytes = new byte[respLen];
        ReadExact(stream, respBytes, respLen);
        return Encoding.UTF8.GetString(respBytes);
    }

    private static async Task<int?> FindMuxDeviceIdAsync(string? udid)
    {
        var normalizedTarget = udid?.Replace("-", string.Empty).Trim();

        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var client = new TcpClient();
            using var cts = new System.Threading.CancellationTokenSource(ConnectTimeoutMs);
            await client.ConnectAsync(MuxHost, MuxPort, cts.Token).ConfigureAwait(false);
            client.ReceiveTimeout = 1500;
            client.SendTimeout = 1500;

            using var stream = client.GetStream();
            SendMux(stream, 1, "<plist version=\"1.0\"><dict><key>MessageType</key><string>ListDevices</string></dict></plist>");
            var listXml = ReadMux(stream);

            var doc = ParseXml(listXml);
            var array = doc?.Root?.Element("dict")?.Element("array");
            if (array is not null)
            {
                int? firstId = null;
                foreach (var devDict in array.Elements("dict"))
                {
                    var top = ReadDictFlat(devDict);
                    if (!top.TryGetValue("DeviceID", out var idStr) || !int.TryParse(idStr, out var devId))
                        continue;
                    firstId ??= devId;

                    if (string.IsNullOrEmpty(normalizedTarget))
                        return devId;

                    var propsDict = devDict.Element("dict");
                    if (propsDict is not null)
                    {
                        var props = ReadDictFlat(propsDict);
                        if (props.TryGetValue("SerialNumber", out var serial) &&
                            string.Equals(serial.Replace("-", string.Empty).Trim(), normalizedTarget, StringComparison.OrdinalIgnoreCase))
                            return devId;
                    }
                }

                if (firstId is not null)
                    return firstId;
            }

            if (attempt == 0)
                await Task.Delay(250).ConfigureAwait(false);
        }

        return null;
    }

    private static void SendMux(NetworkStream stream, int tag, string xml)
    {
        var body = Encoding.UTF8.GetBytes(xml);
        var header = new byte[16];
        BitConverter.GetBytes(16 + body.Length).CopyTo(header, 0);
        BitConverter.GetBytes(1).CopyTo(header, 4);
        BitConverter.GetBytes(8).CopyTo(header, 8);
        BitConverter.GetBytes(tag).CopyTo(header, 12);
        stream.Write(header, 0, 16);
        stream.Write(body, 0, body.Length);
    }

    private static string ReadMux(NetworkStream stream)
    {
        var header = new byte[16];
        ReadExact(stream, header, 16);
        var total = BitConverter.ToInt32(header, 0);
        var bodyLen = total - 16;
        if (bodyLen <= 0 || bodyLen > 256 * 1024) throw new InvalidDataException("Invalid usbmuxd packet length.");
        var body = new byte[bodyLen];
        ReadExact(stream, body, bodyLen);
        return Encoding.UTF8.GetString(body);
    }

    private static void ReadExact(Stream stream, byte[] buffer, int count)
    {
        var offset = 0;
        while (offset < count)
        {
            var read = stream.Read(buffer, offset, count - offset);
            if (read <= 0) throw new EndOfStreamException();
            offset += read;
        }
    }

    private static XDocument? ParseXml(string xml)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), PlistReaderSettings);
            return XDocument.Load(reader);
        }
        catch { return null; }
    }

    private static Dictionary<string, string> ParsePlistDict(string xml)
    {
        var dict = ParseXml(xml)?.Root?.Element("dict");
        return dict is null ? new() : ReadDictFlat(dict);
    }

    private static Dictionary<string, string> ParseLockdownValueDict(string xml)
    {
        var rootDict = ParseXml(xml)?.Root?.Element("dict");
        if (rootDict is null) return new();

        string? pendingKey = null;
        foreach (var el in rootDict.Elements())
        {
            if (el.Name == "key") pendingKey = el.Value.Trim();
            else if (pendingKey == "Value" && el.Name == "dict")
                return ReadDictFlat(el);
            else pendingKey = null;
        }
        return new();
    }

    private static string ParseLockdownScalarValue(string xml)
    {
        var rootDict = ParseXml(xml)?.Root?.Element("dict");
        if (rootDict is null) return string.Empty;

        string? pendingKey = null;
        foreach (var el in rootDict.Elements())
        {
            if (el.Name == "key") pendingKey = el.Value.Trim();
            else if (pendingKey == "Value" && el.Name is { LocalName: "string" or "integer" })
                return el.Value.Trim();
            else pendingKey = null;
        }
        return string.Empty;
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
                pendingKey = null;
            }
        }
        return result;
    }

    private static string Get(Dictionary<string, string> dict, string key) =>
        dict.TryGetValue(key, out var v) ? v : string.Empty;
}
