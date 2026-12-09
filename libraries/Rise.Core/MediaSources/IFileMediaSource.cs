namespace Screenbox.Core.MediaSources;

/// <summary>
/// Represents a media source backed by a local or network file path.
/// </summary>
public interface IFileMediaSource : IMediaSource
{
    /// <summary>
    /// Gets the absolute path of the file on disk or network.
    /// </summary>
    string Path { get; }

    /// <summary>
    /// Gets the file extension, including the leading period (e.g., ".mp4").
    /// </summary>
    string FileType { get; }
}
