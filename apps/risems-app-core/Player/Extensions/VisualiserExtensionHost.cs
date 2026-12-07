namespace Rise.App.Player.Extensions;

// Holds the visualiser extension loaded from an installed .rmpx extension. Null until one is installed and loaded.
internal static class VisualiserExtensionHost
{
    internal static VisualiserSession? Renderer { get; set; }
}
