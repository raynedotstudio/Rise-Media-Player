namespace Rise.App.Player;

// Works out the displayed aspect ratio of a video from mpv's dimensions and rotation.
public static class VideoAspectRules
{
    // Rotations of 90 or 270 degrees swap width and height. Falls back to mpv's reported aspect when the size is unknown.
    public static double Resolve(double width, double height, double rotation, double reportedAspect)
    {
        if (rotation is 90 or 270) (width, height) = (height, width);
        if (width > 0 && height > 0) return width / height;
        return reportedAspect;
    }
}
