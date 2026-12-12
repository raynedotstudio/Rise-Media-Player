namespace Rise.App.Player;

public sealed record ChapterItem(string Title, double TimeMs, double EndMs = 0)
{
    // Start time and the span up to the next chapter, e.g. "1:02 - 3:45".
    public string TimeRange => $"{PlayerViewModel.FormatTime((long)TimeMs)} - {PlayerViewModel.FormatTime((long)EndMs)}";
}
