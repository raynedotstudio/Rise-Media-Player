using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Rise.App.Player.Services;
using System;

namespace Rise.App.Player;

// Notice position picker shared by Settings and onboarding. The value is true for Bottom and false for Top.
public sealed partial class NoticePositionSettingCard : UserControl
{
    public static readonly DependencyProperty IsAtBottomProperty = DependencyProperty.Register(
        nameof(IsAtBottom),
        typeof(bool),
        typeof(NoticePositionSettingCard),
        new PropertyMetadata(false, OnIsAtBottomChanged));

    public NoticePositionSettingCard()
    {
        InitializeComponent();
    }

    public event EventHandler? Changed;

    public bool IsAtBottom
    {
        get => (bool)GetValue(IsAtBottomProperty);
        set => SetValue(IsAtBottomProperty, value);
    }

    private static void OnIsAtBottomChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ComboBoxTagHelper.SelectByTag(((NoticePositionSettingCard)d).PositionCombo, (bool)e.NewValue ? "Bottom" : "Top");

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PositionCombo.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        var atBottom = tag == "Bottom";
        if (atBottom == IsAtBottom) return;
        IsAtBottom = atBottom;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
