using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;

namespace Rise.ContentHub;

// The content hub window. The sidebar is driven by sidebar.json in the app's local data folder. Right-click unpins an item.
// The hub hosts no player UI. Home, Settings and file opening are handed to the installed Rise Media Player.
public sealed class ContentHubWindow : Window
{
    // Application user model ID of Rise Media Player (package rayne.studio.risems.core, app id "App").
    private const string PlayerAppUserModelId = "rayne.studio.risems.core_40tw730p5tmar!App";
    private const string PlayerSettingsUri = "risems-settings:";
    private static readonly string DataFolder = ApplicationData.Current.LocalFolder.Path;

    private readonly SidebarDocument layout;
    private readonly NavigationView sidebar;
    private readonly Grid pageHost;

    public ContentHubWindow()
    {
        layout = SidebarConfig.Load(DataFolder);
        foreach (var item in layout.Items) item.Title = ResourceStrings.Get(item.Label);

        Title = ResourceStrings.Get("Window_Title");

        sidebar = new NavigationView
        {
            IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
            IsSettingsVisible = false,
            PaneDisplayMode = NavigationViewPaneDisplayMode.Left,
            IsPaneOpen = true,
            OpenPaneLength = 220,
        };
        sidebar.SelectionChanged += OnSelectionChanged;

        pageHost = new Grid();
        sidebar.Content = pageHost;
        Content = sidebar;

        Rebuild();
    }

    // Fills the sidebar with the pinned items in saved order. Settings is pinned to the footer; the rest are menu items.
    private void Rebuild()
    {
        sidebar.SelectionChanged -= OnSelectionChanged;
        var menu = new List<NavigationViewItem>();
        var footer = new List<NavigationViewItem>();
        foreach (var item in layout.Items.Where(i => i.Pinned))
        {
            var entry = new NavigationViewItem
            {
                Content = item.Title,
                Icon = new FontIcon { Glyph = item.Glyph },
                Tag = item.Id,
            };
            entry.ContextFlyout = BuildContextFlyout(item.Id);
            if (item.Kind == "settings") footer.Add(entry);
            else menu.Add(entry);
        }
        sidebar.MenuItemsSource = menu;
        sidebar.FooterMenuItems.Clear();
        foreach (var entry in footer) sidebar.FooterMenuItems.Add(entry);
        sidebar.SelectionChanged += OnSelectionChanged;
        if (menu.Count > 0) sidebar.SelectedItem = menu[0];
    }

    private MenuFlyout BuildContextFlyout(string id)
    {
        var flyout = new MenuFlyout();
        var unpin = new MenuFlyoutItem { Text = ResourceStrings.Get("Sidebar_Unpin") };
        unpin.Click += (_, _) => SetPinned(id, false);
        flyout.Items.Add(unpin);
        return flyout;
    }

    private void SetPinned(string id, bool pinned)
    {
        var item = layout.Items.FirstOrDefault(i => i.Id == id);
        if (item == null) return;
        item.Pinned = pinned;
        SidebarConfig.Save(DataFolder, layout);
        Rebuild();
    }

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem { Tag: string tag }) return;
        var item = layout.Items.FirstOrDefault(i => i.Id == tag);
        if (item == null) return;

        if (item.Kind == "action")
        {
            if (item.Service == "player.openMedia" || item.Service == "player.addMediaFolders") _ = OpenFilesInPlayerAsync();
            else _ = OpenPlayerAsync();
            return;
        }

        if (item.Kind == "settings")
        {
            ShowPage(BuildSettingsPage());
            return;
        }

        ShowPage(item.Id == "home" ? BuildHomePage() : Placeholder(item.Title));
    }

    private void ShowPage(UIElement page)
    {
        pageHost.Children.Clear();
        pageHost.Children.Add(page);
    }

    private static UIElement Placeholder(string title) => new TextBlock
    {
        Text = title,
        Margin = new Thickness(24),
    };

    // The hub cannot read the player's recent items, so Home offers a button that opens the player on its own home page.
    private UIElement BuildHomePage()
    {
        var panel = new StackPanel { Spacing = 12, Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = ResourceStrings.Get("Nav_Home"), FontSize = 24 });
        var open = new Button { Content = ResourceStrings.Get("Home_OpenPlayer") };
        open.Click += (_, _) => _ = OpenPlayerAsync();
        panel.Children.Add(open);
        return panel;
    }

    private UIElement BuildSettingsPage()
    {
        var panel = new StackPanel { Spacing = 12, Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = ResourceStrings.Get("Settings_Title"), FontSize = 24 });

        var openPlayerSettings = new Button { Content = ResourceStrings.Get("Settings_OpenPlayer") };
        openPlayerSettings.Click += (_, _) => _ = Launcher.LaunchUriAsync(new Uri(PlayerSettingsUri)).AsTask();
        panel.Children.Add(openPlayerSettings);

        var expander = new Expander { Header = ResourceStrings.Get("Settings_CustomiseSidebar"), HorizontalAlignment = HorizontalAlignment.Stretch };
        var list = new StackPanel { Spacing = 8 };
        foreach (var item in layout.Items.Where(i => i.Kind != "settings"))
        {
            var id = item.Id;
            var toggle = new ToggleSwitch { Header = item.Title, IsOn = item.Pinned };
            toggle.Toggled += (_, _) => SetPinned(id, toggle.IsOn);
            list.Children.Add(toggle);
        }
        expander.Content = list;
        panel.Children.Add(expander);
        return panel;
    }

    // Opens the player with no arguments, which lands on its home page.
    private static Task<bool> OpenPlayerAsync() =>
        Launcher.LaunchUriAsync(new Uri($"shell:AppsFolder\\{PlayerAppUserModelId}")).AsTask();

    // Hands chosen files to the player so they play there.
    private async Task OpenFilesInPlayerAsync()
    {
        var picker = new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        picker.FileTypeFilter.Add("*");
        var files = await picker.PickMultipleFilesAsync();
        if (files.Count == 0) return;

        var options = new LauncherOptions { TargetApplicationPackageFamilyName = "rayne.studio.risems.core_40tw730p5tmar" };
        foreach (var file in files)
            await Launcher.LaunchFileAsync(file, options);
    }
}