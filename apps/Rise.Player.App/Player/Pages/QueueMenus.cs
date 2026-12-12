using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Rise.App.Player.Services;

namespace Rise.App.Player;

// Context menus for the queue list. Every item drives a view-model command, so the menus hold no playback state.
internal static class QueueMenus
{
    internal static MenuFlyout ForItem(PlayerViewModel model, QueueItem item)
    {
        var flyout = new MenuFlyout();
        flyout.Items.Add(new MenuFlyoutItem { Text = Strings.Get("Queue_PlayItem.Text"), Icon = new FontIcon { FontFamily = (FontFamily)Application.Current.Resources["MediaPlayerIcons"], Glyph = "\uE768" }, Command = model.PlayQueueItemCommand, CommandParameter = item });
        flyout.Items.Add(new MenuFlyoutItem { Text = Strings.Get("Menu_Open_File_Location.Text"), Icon = new FontIcon { Glyph = "\uE838" }, Command = model.OpenQueueItemFileLocationCommand, CommandParameter = item, IsEnabled = !MediaSource.IsStream(item.Path) && !MediaSource.IsDisc(item.Path) && System.IO.File.Exists(item.Path) });
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(new MenuFlyoutItem { Text = Strings.Get("Queue_MoveUp.Text"), Icon = new FontIcon { Glyph = "\uE70E" }, Command = model.MoveQueueItemUpCommand, CommandParameter = item, IsEnabled = item.Index > 0 });
        flyout.Items.Add(new MenuFlyoutItem { Text = Strings.Get("Queue_MoveDown.Text"), Icon = new FontIcon { Glyph = "\uE70D" }, Command = model.MoveQueueItemDownCommand, CommandParameter = item, IsEnabled = item.Index < model.QueueItems.Count - 1 });
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(new MenuFlyoutItem { Text = Strings.Get("Queue_RemoveItem.Text"), Icon = new FontIcon { Glyph = "\uE74D" }, Command = model.RemoveQueueItemCommand, CommandParameter = item });
        return flyout;
    }

    internal static MenuFlyout ForArea(PlayerViewModel model)
    {
        var flyout = new MenuFlyout();
        flyout.Items.Add(new ToggleMenuFlyoutItem { Text = Strings.Get("Queue_Shuffle.Text"), IsChecked = model.IsShuffling, Command = model.ToggleShuffleCommand, IsEnabled = model.CanShuffle });
        flyout.Items.Add(new ToggleMenuFlyoutItem { Text = model.RepeatText, IsChecked = model.IsRepeating, Command = model.ToggleRepeatCommand, IsEnabled = model.CanRepeat });
        return flyout;
    }
}
