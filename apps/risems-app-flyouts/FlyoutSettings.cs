using Windows.Storage;

internal static class FlyoutSettings
{
    private const string VerticalKey = "FlyoutVertical";

    public static bool Vertical
    {
        get => ApplicationData.Current.LocalSettings.Values.TryGetValue(VerticalKey, out var value) && value is bool b && b;
        set => ApplicationData.Current.LocalSettings.Values[VerticalKey] = value;
    }
}
