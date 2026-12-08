using System;
using Microsoft.UI.Xaml.Controls;

namespace Rise.App.Player;

internal static class ComboBoxTagHelper
{
    // Selects the item whose tag matches, or the first item when none does and selectFirstWhenMissing is set.
    internal static void SelectByTag(ComboBox combo, string tag, bool selectFirstWhenMissing = false)
    {
        for (var i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboBoxItem item && string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = i;
                return;
            }
        }
        if (selectFirstWhenMissing && combo.Items.Count > 0) combo.SelectedIndex = 0;
    }
}
