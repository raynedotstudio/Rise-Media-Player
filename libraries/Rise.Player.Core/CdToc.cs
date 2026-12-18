using System;
using System.Collections.Generic;

namespace Rise.App.Player;

// One physical track in the disc table of contents. Sector counts are derived from the next track or the lead-out.
public sealed record CdTocTrack(int Number, int StartLba, int SectorCount, bool IsAudio)
{
    public TimeSpan Duration => TimeSpan.FromTicks((long)Math.Round(SectorCount * (TimeSpan.TicksPerSecond / 75d)));
}

// The parsed CD table of contents. Used for durations, track boundaries and the MusicBrainz disc ID.
public sealed record CdToc(int FirstTrack, int LastTrack, int LeadOutLba, IReadOnlyList<CdTocTrack> Tracks)
{
    private const int DescriptorSize = 8;
    private const int LeadOutTrackNumber = 0xAA;

    // Parses the buffer returned by IOCTL_CDROM_READ_TOC. Length excludes its own two bytes.
    public static CdToc? TryParse(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4 + DescriptorSize) return null;

        var total = Math.Min(data.Length, Math.Max(4, ((data[0] << 8) | data[1]) + 2));
        var first = data[2];
        var last = data[3];
        if (first == 0 || first > 99 || last < first || last > 99) return null;

        var entries = new List<(int Number, int Start, bool Audio)>();
        var leadOut = -1;
        for (var offset = 4; offset + DescriptorSize <= total; offset += DescriptorSize)
        {
            var number = data[offset + 2];
            var control = data[offset + 1] & 0x0F;
            var lba = (data[offset + 4] << 24) | (data[offset + 5] << 16) | (data[offset + 6] << 8) | data[offset + 7];
            if (number == LeadOutTrackNumber) leadOut = lba;
            else if (number >= first && number <= last) entries.Add((number, lba, (control & 0x04) == 0));
        }

        if (leadOut < 0 || entries.Count == 0) return null;
        entries.Sort((left, right) => left.Number.CompareTo(right.Number));

        var tracks = new List<CdTocTrack>(entries.Count);
        for (var i = 0; i < entries.Count; i++)
        {
            var end = i + 1 < entries.Count ? entries[i + 1].Start : leadOut;
            var sectors = Math.Max(0, end - entries[i].Start);
            tracks.Add(new CdTocTrack(entries[i].Number, entries[i].Start, sectors, entries[i].Audio));
        }
        return new CdToc(first, last, leadOut, tracks);
    }
}
