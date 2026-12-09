using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Threading.Tasks;
using Rise.App.Player.Services;

namespace Rise.App.Player;

public sealed partial class SettingsLibraryPage : UserControl
{
    private bool initializing;

    public SettingsLibraryPage()
    {
        InitializeComponent();
    }

    public PlayerViewModel ViewModel { get; set; } = null!;

    internal SettingsViewModel Settings { get; set; } = null!;

    internal void SetInitializing(bool value) => initializing = value;

    internal void SyncFromState()
    {
        initializing = true;
        try
        {
            AmmSection.Visibility = ShellContextMenuRegistrar.IsAmmInstalled() ? Visibility.Visible : Visibility.Collapsed;
            var (ammMenu, ammProps, ammConv) = PlayerSettings.LoadAmmContextMenu();
            AmmShowMenuToggle.IsOn = ammMenu;
            AmmShowPropertiesToggle.IsOn = ammProps;
            AmmShowConvertToggle.IsOn = ammConv;
            AmmShowPropertiesToggle.IsEnabled = ammMenu;
            AmmShowConvertToggle.IsEnabled = ammMenu;
        }
        finally
        {
            initializing = false;
        }
    }

    private void OnAmmContextMenuToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        bool menuOn = AmmShowMenuToggle.IsOn;
        AmmShowPropertiesToggle.IsEnabled = menuOn;
        AmmShowConvertToggle.IsEnabled = menuOn;
        PlayerSettings.SaveAmmContextMenu(
            menuOn,
            AmmShowPropertiesToggle.IsOn,
            AmmShowConvertToggle.IsOn);
        _ = Task.Run(() =>
        {
            try { ShellContextMenuRegistrar.Register(); }
            catch { }
        });
    }
}
