using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Rise.Amm;

public sealed partial class SongLyricsPage : Page
{
    public SongPropertiesViewModel ViewModel { get; private set; } = null!;

    public SongLyricsPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is SongPropertiesViewModel vm)
        {
            ViewModel = vm;
            Bindings.Update();
        }
        base.OnNavigatedTo(e);
    }

    private void OnApplyEmptyEditorClick(object sender, RoutedEventArgs e)
    {
        ViewModel.ApplyEditorLyricsCommand.Execute(null);
        EmptyEditorFlyout.Hide();
    }

    private void OnApplyLyricsEditorClick(object sender, RoutedEventArgs e)
    {
        ViewModel.ApplyEditorLyricsCommand.Execute(null);
        LyricsEditorFlyout.Hide();
    }
}
