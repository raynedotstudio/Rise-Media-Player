using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;

namespace Rise.App.Player;

public sealed partial class WelcomePage : UserControl
{
    public event EventHandler? GetStartedRequested;

    public WelcomePage()
    {
        InitializeComponent();
    }

    private void OnGetStartedClick(object sender, RoutedEventArgs e)
    {
        PlayerSettings.SaveHasSeenWelcome();
        GetStartedRequested?.Invoke(this, EventArgs.Empty);
    }
}
