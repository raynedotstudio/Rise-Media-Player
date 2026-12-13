using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;

namespace Rise.App.Player;

// Auto-resume toggle shared by Settings and onboarding. The host decides where the value is saved.
public sealed partial class AutoResumeSettingCard : UserControl
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.Register(
        nameof(IsOn),
        typeof(bool),
        typeof(AutoResumeSettingCard),
        new PropertyMetadata(false, OnIsOnChanged));

    public static readonly DependencyProperty IsToggleEnabledProperty = DependencyProperty.Register(
        nameof(IsToggleEnabled),
        typeof(bool),
        typeof(AutoResumeSettingCard),
        new PropertyMetadata(true, OnIsToggleEnabledChanged));

    public AutoResumeSettingCard()
    {
        InitializeComponent();
    }

    public event EventHandler? Changed;

    public bool IsOn
    {
        get => (bool)GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    // Greys the toggle out when position history is off.
    public bool IsToggleEnabled
    {
        get => (bool)GetValue(IsToggleEnabledProperty);
        set => SetValue(IsToggleEnabledProperty, value);
    }

    private static void OnIsOnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((AutoResumeSettingCard)d).Toggle.IsOn = (bool)e.NewValue;

    private static void OnIsToggleEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((AutoResumeSettingCard)d).Toggle.IsEnabled = (bool)e.NewValue;

    private void OnToggled(object sender, RoutedEventArgs e)
    {
        if (IsOn == Toggle.IsOn) return;
        IsOn = Toggle.IsOn;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
