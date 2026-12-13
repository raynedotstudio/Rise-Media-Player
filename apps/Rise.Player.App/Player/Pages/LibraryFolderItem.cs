using System;
using System.IO;

namespace Rise.App.Player;

// One library folder row. Name is derived from the path so the settings template binds plain properties.
public sealed class LibraryFolderItem
{
    public LibraryFolderItem(string path)
    {
        Path = path;
        Name = GetName(path);
    }

    public string Path { get; }

    public string Name { get; }

    private static string GetName(string path)
    {
        var name = System.IO.Path.GetFileName(path.TrimEnd('\\', '/'));
        return string.IsNullOrEmpty(name) ? path : name;
    }
}
