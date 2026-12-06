using Rise.Visualiser;

namespace Rise.App.Player.Extensions;

// Holds the visualiser renderer loaded from an installed .risex extension. Null until one is installed and loaded.
internal static class VisualiserExtensionHost
{
    internal static IVisualiserRenderer? Renderer { get; set; }
}
