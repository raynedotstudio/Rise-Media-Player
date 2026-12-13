namespace Rise.App.Player;

public readonly record struct ArgbColor(byte Alpha, byte Red, byte Green, byte Blue);

public readonly record struct OmbrePalette(ArgbColor TopStart, ArgbColor TopEnd, ArgbColor BottomStart, ArgbColor BottomEnd);

public readonly record struct AcrylicPalette(ArgbColor Tint, ArgbColor Fallback, double TintOpacity, double TintLuminosityOpacity);

// Colour choices for the player's overlays and visualiser backdrop, separated from the XAML that applies them.
public static class PlayerThemePalette
{
    private static readonly ArgbColor Transparent = new(0x00, 0x00, 0x00, 0x00);
    private static readonly ArgbColor TransparentWhite = new(0x00, 0xFF, 0xFF, 0xFF);

    public static OmbrePalette Ombre(bool lightTheme) => lightTheme
        ? new OmbrePalette(
            new ArgbColor(0xCC, 0xFF, 0xFF, 0xFF),
            TransparentWhite,
            TransparentWhite,
            new ArgbColor(0xE6, 0xFF, 0xFF, 0xFF))
        : new OmbrePalette(
            new ArgbColor(0x99, 0x00, 0x00, 0x00),
            Transparent,
            Transparent,
            new ArgbColor(0xB8, 0x00, 0x00, 0x00));

    public static AcrylicPalette Visualiser(bool lightTheme) => lightTheme
        ? new AcrylicPalette(new ArgbColor(0xFF, 0xF5, 0xF5, 0xF5), new ArgbColor(0xB8, 0xF5, 0xF5, 0xF5), 0.50, 0.55)
        : new AcrylicPalette(new ArgbColor(0xFF, 0x1A, 0x1A, 0x1A), new ArgbColor(0xB3, 0x1A, 0x1A, 0x1A), 0.40, 0.50);
}
