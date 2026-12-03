using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Rise.Amm;

public sealed partial class SongFilePage : Page
{
    public SongPropertiesViewModel ViewModel { get; private set; } = null!;

    public SongFilePage()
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

    private void OnApplyCreatedDateClick(object sender, RoutedEventArgs e)
    {
        ViewModel.ApplyCreatedDateCommand.Execute(null);
        CreatedDateFlyout.Hide();
    }

    private void OnCancelCreatedDateClick(object sender, RoutedEventArgs e) => CreatedDateFlyout.Hide();

    private void OnApplyModifiedDateClick(object sender, RoutedEventArgs e)
    {
        ViewModel.ApplyModifiedDateCommand.Execute(null);
        ModifiedDateFlyout.Hide();
    }

    private void OnCancelModifiedDateClick(object sender, RoutedEventArgs e) => ModifiedDateFlyout.Hide();
}
