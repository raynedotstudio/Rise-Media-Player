using System;
using System.IO;

namespace Rise.App.Player;

// Portable state for the Advanced Metadata Manager context menu. OS registration is done by IShellIntegration.
internal static class ShellContextMenuRegistrar
{
	private static string IconFolder => Path.Combine(AppContext.BaseDirectory, "Assets", "Amm");

	internal static string PropertiesIconPath => Path.Combine(IconFolder, "properties.ico");

	internal static string ConvertIconPath => Path.Combine(IconFolder, "convert.ico");

	internal static bool IsAmmInstalled() =>
		PlayerSettings.IsComponentEnabled("Amm") &&
		File.Exists(Path.Combine(Player.Extensions.ExtensionStore.InstallFolderFor(Player.Extensions.ExtensionStore.AmmExtensionId), Player.Extensions.ExtensionStore.ManifestName));
}
