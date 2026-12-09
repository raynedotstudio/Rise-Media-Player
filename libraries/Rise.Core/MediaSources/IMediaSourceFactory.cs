using System;

namespace Screenbox.Core.MediaSources;

public interface IMediaSourceFactory
{
    IMediaSource Create(Uri uri);

    IMediaSource Create(string pathOrUri);
}
