using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Rise.App.Player;

// Adaptive theme toggle shared by Settings and onboarding. The host decides where the value is saved.
public sealed partial class AdaptiveThemeSettingCard : UserControl
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.Register(
        nameof(IsOn),
        typeof(bool),
        typeof(AdaptiveThemeSettingCard),
        new PropertyMetadata(false, OnIsOnChanged));

    public AdaptiveThemeSettingCard()
    {
        InitializeComponent();
    }

    public event EventHandler? Changed;

    public bool IsOn
    {
        get => (bool)GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    private static void OnIsOnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((AdaptiveThemeSettingCard)d).Toggle.IsOn = (bool)e.NewValue;

    private void OnToggled(object sender, RoutedEventArgs e)
    {
        if (IsOn == Toggle.IsOn) return;
        IsOn = Toggle.IsOn;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
