namespace Rise.App.Player;

public sealed class LibraryDebugGroupRow
{
    public LibraryDebugGroupRow(string name, int trackCount)
    {
        Name = name;
        TrackCount = trackCount;
    }

    public string Name { get; }
    public int TrackCount { get; }
    public string TrackCountText => TrackCount == 1 ? "1 track" : $"{TrackCount} tracks";
}
