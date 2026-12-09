using System.IO;

namespace Rise.App.Player;

public static class LibraryFolderHelper
{
    public static string GetFolderName(string path)
    {
        var name = Path.GetFileName(path.TrimEnd('\\', '/'));
        return string.IsNullOrEmpty(name) ? path : name;
    }

    public static string GetLocationCount(int count)
    {
        return count == 1
            ? $"{count} location specified"
            : $"{count} locations specified";
    }
}
