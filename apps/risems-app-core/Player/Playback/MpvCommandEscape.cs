namespace Rise.App.Player;

// Quotes a value for an mpv command string such as load-script "path".
internal static class MpvCommandEscape
{
    public static string Quote(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
