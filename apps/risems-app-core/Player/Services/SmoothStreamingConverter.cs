using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Rise.App.Player;

internal static class SmoothStreamingConverter
{
    internal static bool IsSmoothStreamingManifest(string xmlContent) =>
        xmlContent.Contains("<SmoothStreamingMedia", StringComparison.OrdinalIgnoreCase);

    internal static bool HasDrmProtection(string xmlContent) =>
        xmlContent.Contains("<Protection", StringComparison.OrdinalIgnoreCase) ||
        xmlContent.Contains("<ContentProtection", StringComparison.OrdinalIgnoreCase);

    internal static string ConvertToDashMpdFile(string manifestXml, Uri manifestUri)
    {
        var doc = XDocument.Parse(manifestXml);
        var root = doc.Root ?? throw new InvalidOperationException("Invalid Smooth Streaming manifest.");
        var timescale = ParseLong(root.Attribute("TimeScale")?.Value, 10_000_000);
        var durationTicks = ParseLong(root.Attribute("Duration")?.Value, 0);
        var durationSeconds = durationTicks > 0 ? durationTicks / (double)timescale : 0;
        var isLive = string.Equals(root.Attribute("IsLive")?.Value, "TRUE", StringComparison.OrdinalIgnoreCase);

        var baseUri = manifestUri.AbsoluteUri;
        var queryIdx = baseUri.IndexOf('?');
        var pathPart = queryIdx >= 0 ? baseUri[..queryIdx] : baseUri;
        var lastSlash = pathPart.LastIndexOf('/');
        var baseUrl = lastSlash >= 0 ? pathPart[..(lastSlash + 1)] : pathPart + "/";

        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        sb.Append("<MPD xmlns=\"urn:mpeg:dash:schema:mpd:2011\" type=\"")
          .Append(isLive ? "dynamic" : "static").Append("\"");
        if (!isLive && durationSeconds > 0)
            sb.Append(" mediaPresentationDuration=\"PT").Append(durationSeconds.ToString("0.###", CultureInfo.InvariantCulture)).Append("S\"");
        sb.AppendLine(" minBufferTime=\"PT2S\" profiles=\"urn:mpeg:dash:profile:isoff-live:2011\">");
        sb.AppendLine("  <Period>");
        sb.Append("    <BaseURL>").Append(SecurityElement.Escape(baseUrl)).AppendLine("</BaseURL>");

        var setId = 0;
        foreach (var stream in root.Elements("StreamIndex"))
        {
            var type = stream.Attribute("Type")?.Value?.ToLowerInvariant();
            if (type is not ("video" or "audio")) continue;

            var urlTemplate = stream.Attribute("Url")?.Value;
            if (string.IsNullOrWhiteSpace(urlTemplate)) continue;

            var streamTimescale = ParseLong(stream.Attribute("TimeScale")?.Value, timescale);
            var lang = stream.Attribute("Language")?.Value;
            var dashMedia = Regex.Replace(urlTemplate, @"\{bitrate\}", "$Bandwidth$", RegexOptions.IgnoreCase);
            dashMedia = Regex.Replace(dashMedia, @"\{start\s*time\}", "$Time$", RegexOptions.IgnoreCase);

            sb.Append("    <AdaptationSet id=\"").Append(setId++).Append("\" contentType=\"").Append(type).Append("\"");
            if (!string.IsNullOrWhiteSpace(lang))
                sb.Append(" lang=\"").Append(SecurityElement.Escape(lang)).Append("\"");
            sb.AppendLine(">");

            sb.Append("      <SegmentTemplate timescale=\"").Append(streamTimescale).Append("\" media=\"")
              .Append(SecurityElement.Escape(dashMedia)).AppendLine("\">");
            sb.AppendLine("        <SegmentTimeline>");

            long currentTime = 0;
            foreach (var c in stream.Elements("c"))
            {
                var tAttr = c.Attribute("t")?.Value;
                if (!string.IsNullOrEmpty(tAttr) && long.TryParse(tAttr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var t))
                    currentTime = t;
                var d = ParseLong(c.Attribute("d")?.Value, 0);
                var r = ParseLong(c.Attribute("r")?.Value, 1);
                if (d <= 0) continue;
                sb.Append("          <S t=\"").Append(currentTime).Append("\" d=\"").Append(d).Append("\"");
                if (r > 1) sb.Append(" r=\"").Append(r - 1).Append("\"");
                sb.AppendLine(" />");
                currentTime += d * Math.Max(1, r);
            }

            sb.AppendLine("        </SegmentTimeline>");
            sb.AppendLine("      </SegmentTemplate>");

            var repIdx = 0;
            foreach (var q in stream.Elements("QualityLevel"))
            {
                var bitrate = ParseLong(q.Attribute("Bitrate")?.Value, 0);
                if (bitrate <= 0) continue;
                var width = ParseLong(q.Attribute("MaxWidth")?.Value ?? q.Attribute("Width")?.Value, 0);
                var height = ParseLong(q.Attribute("MaxHeight")?.Value ?? q.Attribute("Height")?.Value, 0);
                var fourCc = q.Attribute("FourCC")?.Value;
                var codecs = MapFourCc(fourCc, type);
                var sampleRate = q.Attribute("SamplingRate")?.Value;

                sb.Append("      <Representation id=\"").Append(type).Append("_").Append(repIdx++)
                  .Append("\" bandwidth=\"").Append(bitrate).Append("\"");
                if (width > 0) sb.Append(" width=\"").Append(width).Append("\"");
                if (height > 0) sb.Append(" height=\"").Append(height).Append("\"");
                if (!string.IsNullOrEmpty(codecs)) sb.Append(" codecs=\"").Append(codecs).Append("\"");
                if (!string.IsNullOrEmpty(sampleRate)) sb.Append(" audioSamplingRate=\"").Append(sampleRate).Append("\"");
                sb.AppendLine(" />");
            }

            sb.AppendLine("    </AdaptationSet>");
        }

        sb.AppendLine("  </Period>");
        sb.AppendLine("</MPD>");

        var tempDir = Path.Combine(Path.GetTempPath(), "RiseMediaPlayer");
        Directory.CreateDirectory(tempDir);
        var mpdPath = Path.Combine(tempDir, $"ism_{Guid.NewGuid():N}.mpd");
        File.WriteAllText(mpdPath, sb.ToString(), Encoding.UTF8);
        return mpdPath;
    }

    private static string MapFourCc(string? fourCc, string type) => (fourCc?.ToUpperInvariant()) switch
    {
        "H264" or "AVC1" => "avc1.4d401f",
        "HEVC" or "HVC1" => "hvc1.1.6.L93.B0",
        "AACL" or "AACP" => "mp4a.40.2",
        "EC-3" => "ec-3",
        _ => type == "video" ? "avc1.4d401f" : "mp4a.40.2"
    };

    private static long ParseLong(string? value, long fallback) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : fallback;
}
