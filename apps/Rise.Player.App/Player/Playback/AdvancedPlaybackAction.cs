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
        new AdvancedPlaybackAction("Tracks and chapters", "Action_Next_Audio_Track", "\uED1F", "cycle aid", PlaybackRequirement.MultipleAudio),
        new("Tracks and chapters", "Action_Next_Video_Track", "\uE714", "cycle vid", PlaybackRequirement.MultipleVideo),
        new("Tracks and chapters", "Action_Next_Subtitle_Track", "\uED1E", "cycle sid", PlaybackRequirement.Subtitles),
        new("Tracks and chapters", "Action_Previous_Chapter", "\uE892", "add chapter -1", PlaybackRequirement.Chapters | PlaybackRequirement.Seekable),
        new("Tracks and chapters", "Action_Next_Chapter", "\uE893", "add chapter 1", PlaybackRequirement.Chapters | PlaybackRequirement.Seekable),
        new("Subtitles and audio", "Action_Toggle_Sub_Visibility", "\uED1E", "cycle sub-visibility", PlaybackRequirement.Subtitles),
        new("Subtitles and audio", "Action_Sub_Earlier", "\uE845", "add sub-delay -0.1", PlaybackRequirement.Subtitles),
        new("Subtitles and audio", "Action_Sub_Later", "\uE846", "add sub-delay 0.1", PlaybackRequirement.Subtitles),
        new("Subtitles and audio", "Action_Reset_Sub_Delay", "\uE777", "set sub-delay 0", PlaybackRequirement.Subtitles),
        new("Subtitles and audio", "Action_Larger_Subs", "\uE8E8", "add sub-scale 0.1", PlaybackRequirement.Subtitles),
        new("Subtitles and audio", "Action_Smaller_Subs", "\uE8E7", "add sub-scale -0.1", PlaybackRequirement.Subtitles),
        new("Subtitles and audio", "Action_Audio_Earlier", "\uE845", "add audio-delay -0.1", PlaybackRequirement.Audio),
        new("Subtitles and audio", "Action_Audio_Later", "\uE846", "add audio-delay 0.1", PlaybackRequirement.Audio),
        new("Subtitles and audio", "Action_Reset_Audio_Delay", "\uE777", "set audio-delay 0", PlaybackRequirement.Audio),
        new("Video adjustments", "Action_Toggle_Deinterlace", "\uE714", "cycle deinterlace", PlaybackRequirement.Video),
        new("Video adjustments", "Action_Toggle_Deband", "\uE714", "cycle deband", PlaybackRequirement.Video),
        new("Video adjustments", "Action_Rotate_Clockwise", "\uE7AD", "cycle-values video-rotate 90 180 270 0", PlaybackRequirement.Video),
        new("Video adjustments", "Action_Brighter", "\uE706", "add brightness 5", PlaybackRequirement.Video),
        new("Video adjustments", "Action_Darker", "\uE708", "add brightness -5", PlaybackRequirement.Video),
        new("Video adjustments", "Action_More_Contrast", "\uE793", "add contrast 5", PlaybackRequirement.Video),
        new("Video adjustments", "Action_Less_Contrast", "\uE793", "add contrast -5", PlaybackRequirement.Video),
        new("Video adjustments", "Action_More_Saturation", "\uE790", "add saturation 5", PlaybackRequirement.Video),
        new("Video adjustments", "Action_Less_Saturation", "\uE790", "add saturation -5", PlaybackRequirement.Video),
        new("Video adjustments", "Action_More_Gamma", "\uE706", "add gamma 5", PlaybackRequirement.Video),
        new("Video adjustments", "Action_Less_Gamma", "\uE708", "add gamma -5", PlaybackRequirement.Video),
        new("Video adjustments", "Action_Aspect_Auto", "\uE799", "set video-aspect-override -1", PlaybackRequirement.Video),
        new("Video adjustments", "Action_Aspect_16_9", "\uE799", "set video-aspect-override 16:9", PlaybackRequirement.Video),
        new("Video adjustments", "Action_Aspect_4_3", "\uE799", "set video-aspect-override 4:3", PlaybackRequirement.Video),
        new("Video adjustments", "Action_Aspect_21_9", "\uE799", "set video-aspect-override 21:9", PlaybackRequirement.Video),
        new("Video adjustments", "Action_Aspect_1_85_1", "\uE799", "set video-aspect-override 1.85", PlaybackRequirement.Video),
        new("Video adjustments", "Action_Aspect_1_1", "\uE799", "set video-aspect-override 1", PlaybackRequirement.Video),
        new("Video adjustments", "Action_Reset_Video", "\uE777", "set brightness 0; set contrast 0; set saturation 0; set gamma 0; set video-rotate 0; set video-aspect-override -1", PlaybackRequirement.Video),
        new("Frames and repeat", "Action_Next_Frame", "\uE893", "frame-step", PlaybackRequirement.Video | PlaybackRequirement.Seekable),
        new("Frames and repeat", "Action_Previous_Frame", "\uE892", "frame-back-step", PlaybackRequirement.Video | PlaybackRequirement.Seekable),
        new("Frames and repeat", "Action_Set_Ab_Loop", "\uE8EE", "ab-loop", PlaybackRequirement.Seekable)
    });
}
