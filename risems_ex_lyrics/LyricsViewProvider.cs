namespace Rise.Lyrics;

public sealed class LyricsViewProvider : ILyricsView
{
    public object Create(ILyricsHost host) => new LyricsView(host);
}
