using System.IO;

namespace Rise.App.Player;

public static class LibraryFolderHelper
{
    public static string GetFolderName(string path)
    {
        var name = Path.GetFileName(path.TrimEnd('\\', '/'));
        return string.IsNullOrEmpty(name) ? path : name;
    }

    public static string GetLocationSummary(int locations, int songs, int videos)
    {
        var locationText = locations == 1 ? $"{locations} location specified" : $"{locations} locations specified";
        return $"{locationText} \u00B7 {songs} songs \u00B7 {videos} videos";
    }
}
