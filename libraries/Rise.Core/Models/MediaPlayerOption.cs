namespace Screenbox.Core.Models;

/// <summary>
/// A media player that files can be opened in. An empty path means the system default.
/// </summary>
public sealed record MediaPlayerOption(string Name, string Path);
