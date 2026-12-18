using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Rise.App.Player;

// Computes the MusicBrainz disc ID from the audio track offsets in the table of contents.
// https://musicbrainz.org/doc/Disc_ID_Calculation
public static class CdDiscId
{
    private const int LeadInFrames = 150;

    public static string Compute(CdToc toc)
    {
        var audio = toc.Tracks.Where(track => track.IsAudio).OrderBy(track => track.Number).ToArray();
        if (audio.Length == 0) return "";

        var builder = new StringBuilder(804);
        builder.Append(audio[0].Number.ToString("X2", CultureInfo.InvariantCulture));
        builder.Append(audio[^1].Number.ToString("X2", CultureInfo.InvariantCulture));
        builder.Append((toc.LeadOutLba + LeadInFrames).ToString("X8", CultureInfo.InvariantCulture));

        var nextTrack = 0;
        for (var number = 1; number <= 99; number++)
        {
            var offset = 0;
            while (nextTrack < audio.Length && audio[nextTrack].Number < number) nextTrack++;
            if (nextTrack < audio.Length && audio[nextTrack].Number == number)
                offset = audio[nextTrack].StartLba + LeadInFrames;
            builder.Append(offset.ToString("X8", CultureInfo.InvariantCulture));
        }

        var hash = SHA1.HashData(Encoding.ASCII.GetBytes(builder.ToString()));
        return Convert.ToBase64String(hash).Replace('+', '.').Replace('/', '_').Replace('=', '-');
    }
}
