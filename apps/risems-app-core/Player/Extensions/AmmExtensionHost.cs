using Rise.Amm;

namespace Rise.App.Player.Extensions;

// Holds the AMM provider loaded from an installed .risex extension. Null until one is installed and loaded.
internal static class AmmExtensionHost
{
    internal static IAmmProvider? Provider { get; set; }
}
