using System.IO;
using Screenbox.Core.Enums;
using Screenbox.Core.Helpers;

namespace Screenbox.Core.MediaSources;

public class FileMediaSource : IFileMediaSource
{
    public string Location => Path;

    public string Path { get; }

    public string FileType { get; }

    public string Name { get; }

    public MediaPlaybackType MediaType { get; }

    public FileMediaSource(string path)
    {
        Path = path;
        FileType = System.IO.Path.GetExtension(path);
        Name = System.IO.Path.GetFileName(path);
        MediaType = FilesHelpers.GetMediaTypeForExtension(FileType);
    }

    public FileMediaSource(FileInfo file) : this(file.FullName)
    {
    }

    public override string ToString() => Location;
}
