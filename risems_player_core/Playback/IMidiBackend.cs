using System;

namespace Rise.App.Player;

public interface IMidiBackend : IDisposable
{
    bool IsSupported { get; }
    void Open(string path);
    PlaybackState GetState();
    void TogglePause();
    void Stop();
    void Seek(long milliseconds);
}

internal sealed class UnsupportedMidiBackend : IMidiBackend
{
    public bool IsSupported => false;

    public void Open(string path) =>
        throw new NotSupportedException("MIDI playback is not available on this platform yet.");

    public PlaybackState GetState() => default;
    public void TogglePause() { }
    public void Stop() { }
    public void Seek(long milliseconds) { }
    public void Dispose() { }
}
