using System;

namespace Screenbox.Core.Models;

public sealed class VideoInfo : IMediaProperties
{
    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string Producers { get; set; } = string.Empty;
    public string Writers { get; set; } = string.Empty;
    public TimeSpan Duration { get; set; }
    public uint Year { get; set; }
    public uint Width { get; set; }
    public uint Height { get; set; }
    public uint Bitrate { get; set; }
}
