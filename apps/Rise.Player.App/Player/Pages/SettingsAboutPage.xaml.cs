using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Threading.Tasks;
using Rise.App.Player.Services;
using Windows.ApplicationModel;
using Windows.System;

namespace Rise.App.Player;

public sealed partial class SettingsAboutPage : UserControl
{
    public SettingsAboutPage()
    {
        InitializeComponent();
        var package = Package.Current;
        var version = package.Id.Version;
        AboutExpander.Header = package.DisplayName;
        AboutExpander.Description = $"{version.Major}.{version.Minor}.{version.Build}.{version.Revision}";
    }

    private void OnOpenDefaultAppsClick(object sender, RoutedEventArgs e) =>
        _ = ErrorDialog.Guard(XamlRoot, OpenDefaultAppsAsync);

    private static async Task OpenDefaultAppsAsync()
    {
        // Packaged apps that declare file types are addressed by their AUMID rather than a registered app name.
        var aumid = Uri.EscapeDataString($"{Windows.ApplicationModel.Package.Current.Id.FamilyName}!App");
        var launched = await Launcher.LaunchUriAsync(new Uri($"ms-settings:defaultapps?registeredAUMID={aumid}"));
        if (!launched)
            await Launcher.LaunchUriAsync(new Uri("ms-settings:defaultapps"));
    }
}