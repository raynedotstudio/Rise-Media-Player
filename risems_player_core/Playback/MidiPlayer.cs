using System;

namespace Rise.App.Player;

public static class MidiPlayer
{
    private static Func<IMidiBackend>? factory;

    // Platform heads register their backend at startup; without one, MIDI is reported as unsupported.
    public static void RegisterBackend(Func<IMidiBackend> create) => factory = create;

    internal static IMidiBackend Create() => factory?.Invoke() ?? new UnsupportedMidiBackend();
}
