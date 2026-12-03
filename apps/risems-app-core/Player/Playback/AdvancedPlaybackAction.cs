using System;
using System.Collections.Generic;

namespace Rise.App.Player;

[Flags]
public enum PlaybackRequirement
{
    None = 0, Audio = 1, Video = 2, Subtitles = 4, MultipleAudio = 8,
    MultipleVideo = 16, MultipleSubtitles = 32, Chapters = 64, Seekable = 128
}

public sealed record AdvancedPlaybackAction(string Group, string Label, string Glyph, string Command,
    PlaybackRequirement Requires = PlaybackRequirement.None);

public static class AdvancedPlaybackActions
{
    public static IReadOnlyList<AdvancedPlaybackAction> All { get; } = Array.AsReadOnly(new[]
    {
        new AdvancedPlaybackAction("Tracks and chapters", "Next audio track", "\uE8D6", "cycle aid", PlaybackRequirement.MultipleAudio),
        new("Tracks and chapters", "Next video track", "\uE714", "cycle vid", PlaybackRequirement.MultipleVideo),
        new("Tracks and chapters", "Next subtitle track", "\uE7F0", "cycle sid", PlaybackRequirement.Subtitles),
        new("Tracks and chapters", "Previous chapter", "\uE892", "add chapter -1", PlaybackRequirement.Chapters | PlaybackRequirement.Seekable),
        new("Tracks and chapters", "Next chapter", "\uE893", "add chapter 1", PlaybackRequirement.Chapters | PlaybackRequirement.Seekable),
        new("Subtitles and audio", "Toggle subtitle visibility", "\uE7F0", "cycle sub-visibility", PlaybackRequirement.Subtitles),
        new("Subtitles and audio", "Subtitles earlier (0.1s)", "\uE845", "add sub-delay -0.1", PlaybackRequirement.Subtitles),
        new("Subtitles and audio", "Subtitles later (0.1s)", "\uE846", "add sub-delay 0.1", PlaybackRequirement.Subtitles),
        new("Subtitles and audio", "Reset subtitle delay", "\uE777", "set sub-delay 0", PlaybackRequirement.Subtitles),
        new("Subtitles and audio", "Larger subtitles", "\uE8E8", "add sub-scale 0.1", PlaybackRequirement.Subtitles),
        new("Subtitles and audio", "Smaller subtitles", "\uE8E7", "add sub-scale -0.1", PlaybackRequirement.Subtitles),
        new("Subtitles and audio", "Audio earlier (0.1s)", "\uE845", "add audio-delay -0.1", PlaybackRequirement.Audio),
        new("Subtitles and audio", "Audio later (0.1s)", "\uE846", "add audio-delay 0.1", PlaybackRequirement.Audio),
        new("Subtitles and audio", "Reset audio delay", "\uE777", "set audio-delay 0", PlaybackRequirement.Audio),
        new("Video adjustments", "Toggle deinterlacing", "\uE714", "cycle deinterlace", PlaybackRequirement.Video),
        new("Video adjustments", "Toggle deband filter", "\uE714", "cycle deband", PlaybackRequirement.Video),
        new("Video adjustments", "Rotate clockwise", "\uE7AD", "cycle-values video-rotate 90 180 270 0", PlaybackRequirement.Video),
        new("Video adjustments", "Brighter", "\uE706", "add brightness 5", PlaybackRequirement.Video),
        new("Video adjustments", "Darker", "\uE708", "add brightness -5", PlaybackRequirement.Video),
        new("Video adjustments", "More contrast", "\uE793", "add contrast 5", PlaybackRequirement.Video),
        new("Video adjustments", "Less contrast", "\uE793", "add contrast -5", PlaybackRequirement.Video),
        new("Video adjustments", "More saturation", "\uE790", "add saturation 5", PlaybackRequirement.Video),
        new("Video adjustments", "Less saturation", "\uE790", "add saturation -5", PlaybackRequirement.Video),
        new("Video adjustments", "More gamma", "\uE706", "add gamma 5", PlaybackRequirement.Video),
        new("Video adjustments", "Less gamma", "\uE708", "add gamma -5", PlaybackRequirement.Video),
        new("Video adjustments", "Aspect ratio: Auto", "\uE799", "set video-aspect-override -1", PlaybackRequirement.Video),
        new("Video adjustments", "Aspect ratio: 16:9", "\uE799", "set video-aspect-override 16:9", PlaybackRequirement.Video),
        new("Video adjustments", "Aspect ratio: 4:3", "\uE799", "set video-aspect-override 4:3", PlaybackRequirement.Video),
        new("Video adjustments", "Aspect ratio: 21:9", "\uE799", "set video-aspect-override 21:9", PlaybackRequirement.Video),
        new("Video adjustments", "Reset video adjustments", "\uE777", "set brightness 0; set contrast 0; set saturation 0; set gamma 0; set video-rotate 0; set video-aspect-override -1", PlaybackRequirement.Video),
        new("Frames and repeat", "Next frame", "\uE893", "frame-step", PlaybackRequirement.Video | PlaybackRequirement.Seekable),
        new("Frames and repeat", "Previous frame", "\uE892", "frame-back-step", PlaybackRequirement.Video | PlaybackRequirement.Seekable),
        new("Frames and repeat", "Set A / B loop point", "\uE8EE", "ab-loop", PlaybackRequirement.Seekable)
    });
}
