using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Rise.App.Player;

public sealed record CdTextTrack(string Title, string Artist);

// Text stored in the CD-TEXT packs. Track number 0 identifies the disc-level title and artist.
public sealed record CdTextInfo(string Title, string Artist, IReadOnlyDictionary<int, CdTextTrack> Tracks)
{
    public static CdTextInfo Empty { get; } = new("", "", new Dictionary<int, CdTextTrack>());
}

// Decodes CD-TEXT packs (18 bytes each) as returned by IOCTL_CDROM_READ_TOC_EX with CD-TEXT format.
public static class CdTextParser
{
    private const byte TitlePack = 0x80;
    private const byte PerformerPack = 0x81;
    private const int PackSize = 18;
    private const int TextSize = 12;

    private readonly record struct Pack(int Sequence, bool Wide, byte[] Text);

    public static CdTextInfo Parse(ReadOnlySpan<byte> packs)
    {
        var groups = new Dictionary<(int Block, byte Type, int Track), List<Pack>>();
        for (var offset = 0; offset + PackSize <= packs.Length; offset += PackSize)
        {
            var type = packs[offset];
            if (type is not (TitlePack or PerformerPack)) continue;
            var track = packs[offset + 1] & 0x7F;
            if (track > 99) continue;

            var sequence = packs[offset + 2];
            var flags = packs[offset + 3];
            var block = (flags >> 4) & 0x07;
            var wide = (flags & 0x80) != 0;
            var key = (block, type, track);
            if (!groups.TryGetValue(key, out var list)) groups[key] = list = new List<Pack>();
            list.Add(new Pack(sequence, wide, packs.Slice(offset + 4, TextSize).ToArray()));
        }
        if (groups.Count == 0) return CdTextInfo.Empty;

        var blocks = groups.Keys.Select(key => key.Block).Distinct().OrderBy(block => block).ToArray();
        var decoded = new Dictionary<(int Block, byte Type, int Track), string>();
        foreach (var (key, list) in groups)
        {
            list.Sort((left, right) => left.Sequence.CompareTo(right.Sequence));
            decoded[key] = Decode(list);
        }

        var blockToUse = blocks.FirstOrDefault(block =>
            decoded.Any(pair => pair.Key.Block == block && pair.Value.Length > 0));
        if (!decoded.Keys.Any(key => key.Block == blockToUse)) return CdTextInfo.Empty;

        string Field(byte type, int track) =>
            decoded.TryGetValue((blockToUse, type, track), out var value) ? value : "";

        var tracks = new Dictionary<int, CdTextTrack>();
        var numbers = decoded.Keys
            .Where(key => key.Block == blockToUse && key.Track > 0)
            .Select(key => key.Track)
            .Distinct()
            .OrderBy(number => number);
        foreach (var number in numbers)
        {
            var title = Field(TitlePack, number);
            var artist = Field(PerformerPack, number);
            if (title.Length > 0 || artist.Length > 0) tracks[number] = new CdTextTrack(title, artist);
        }

        var info = new CdTextInfo(Field(TitlePack, 0), Field(PerformerPack, 0), tracks);
        return info.Title.Length > 0 || info.Artist.Length > 0 || tracks.Count > 0 ? info : CdTextInfo.Empty;
    }

    private static string Decode(List<Pack> packs)
    {
        using var buffer = new MemoryStream(packs.Count * TextSize);
        foreach (var pack in packs) buffer.Write(pack.Text, 0, pack.Text.Length);
        var bytes = buffer.ToArray();

        if (packs[0].Wide)
        {
            var builder = new StringBuilder(bytes.Length / 2);
            for (var i = 0; i + 1 < bytes.Length; i += 2)
            {
                var character = (char)((bytes[i] << 8) | bytes[i + 1]);
                if (character == '\0') break;
                builder.Append(character);
            }
            return builder.ToString().Trim();
        }

        var text = Encoding.Latin1.GetString(bytes);
        var terminator = text.IndexOf('\0');
        if (terminator >= 0) text = text[..terminator];
        return text.Trim();
    }
}
