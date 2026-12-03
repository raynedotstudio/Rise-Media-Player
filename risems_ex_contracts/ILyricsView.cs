using System;
using System.Collections.Generic;

namespace Rise.Lyrics;

// Implemented by the lyrics extension. The host calls Create and places the returned UI element in its sidebar.
// The element is typed as object so this contract does not depend on WinUI.
public interface ILyricsView
{
    // The returned object is the UI element, and it also implements ILyricsActivation.
    object Create(ILyricsHost host);
}

// Lets the host pause word highlighting and scrolling while the panel is hidden.
public interface ILyricsActivation
{
    void SetActive(bool active);
}

// Data and commands the host exposes to the lyrics view.
public interface ILyricsHost
{
    IReadOnlyList<LyricLine> DisplayLines { get; }

    // True while lyrics are being looked up for the current media.
    bool IsLoading { get; }

    LyricLine? ActiveLine { get; }

    bool HasMedia { get; }

    string Source { get; }

    string VideoId { get; }

    string Submitter { get; }

    string SubmitterKeyId { get; }

    long PositionMs { get; }

    // Refreshes the active line from playback before a highlight pass.
    void SyncPosition();

    void Seek(long positionMs);

    // Raised when the display lines, source, or attribution changes.
    event EventHandler? Changed;

    // Raised when the active line changes during playback.
    event EventHandler<LyricLine?>? ActiveLineChanged;
}
