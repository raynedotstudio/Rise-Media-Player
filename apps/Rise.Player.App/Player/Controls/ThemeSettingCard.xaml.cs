using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Rise.App.Player.Services;
using System;

namespace Rise.App.Player;

// Theme picker shared by Settings and onboarding. The value is the ElementTheme name; the host decides where it is saved.
public sealed partial class ThemeSettingCard : UserControl
{
    public static readonly DependencyProperty SelectedThemeProperty = DependencyProperty.Register(
        nameof(SelectedTheme),
        typeof(string),
        typeof(ThemeSettingCard),
        new PropertyMetadata("Default", OnSelectedThemeChanged));

    public ThemeSettingCard()
    {
        InitializeComponent();
    }

    public event Action<string>? ThemeSelected;

    public string SelectedTheme
    {
        get => (string)GetValue(SelectedThemeProperty);
        set => SetValue(SelectedThemeProperty, value);
    }

    private static void OnSelectedThemeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((ThemeSettingCard)d).ShowSelectedTheme((string)e.NewValue);

    private void ShowSelectedTheme(string tag) => ComboBoxTagHelper.SelectByTag(ThemeCombo, tag);

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ThemeCombo.SelectedItem is not ComboBoxItem { Tag: string tag } || tag == SelectedTheme) return;
        SelectedTheme = tag;
        ThemeSelected?.Invoke(tag);
    }
}
