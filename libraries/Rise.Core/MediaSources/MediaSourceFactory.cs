using System;
using System.IO;

namespace Screenbox.Core.MediaSources;

public class MediaSourceFactory : IMediaSourceFactory
{
    public IMediaSource Create(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (uri is { IsAbsoluteUri: true, IsFile: true })
        {
            return Create(uri.LocalPath);
        }

        return new UriMediaSource(uri);
    }

    public IMediaSource Create(string pathOrUri)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pathOrUri);

        if (Uri.TryCreate(pathOrUri, UriKind.Absolute, out Uri? uri) && !uri.IsFile)
        {
            return new UriMediaSource(uri);
        }

        string path = uri is { IsFile: true } ? uri.LocalPath : pathOrUri;
        return new FileMediaSource(Path.GetFullPath(path));
    }
}
