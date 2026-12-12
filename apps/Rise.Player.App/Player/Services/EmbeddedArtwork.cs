using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Rise.App.Player;

internal static class EmbeddedArtwork
{
    internal readonly record struct Result(bool? IsVideo, byte[]? Data, string Error);

    public static Result Read(string path)
    {
        if (MediaSource.IsStream(path) || MediaSource.IsDisc(path)) return new(null, null, "");
        try
        {
            using var file = TagLib.File.Create(path);
            var isVideo = (file.Properties.MediaTypes & TagLib.MediaTypes.Video) != 0;
            if (isVideo) return new(true, null, "");
            var pictures = file.Tag.Pictures;
            var picture = pictures.FirstOrDefault(item => item.Type == TagLib.PictureType.FrontCover)
                ?? pictures.FirstOrDefault(item => item.Data.Count > 0);
            return new(false, picture?.Data.ToArray(), "");
        }
        catch (TagLib.UnsupportedFormatException ex)
        {
            Debug.WriteLine(ex);
            return new(null, null, "");
        }
        catch (Exception ex) when (ex is TagLib.CorruptFileException or IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine(ex);
            return new(null, null, $"Unable to read embedded album art: {ex.Message}");
        }
    }
}
