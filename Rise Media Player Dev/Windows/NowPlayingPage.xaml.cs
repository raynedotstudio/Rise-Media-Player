using CommunityToolkit.Mvvm.Input;
using Microsoft.Toolkit.Uwp.UI;
using Rise.App.UserControls;
using Rise.App.ViewModels;
using Rise.Common.Helpers;
using Rise.Data.ViewModels;
using System.Threading.Tasks;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace Rise.App.Views
{
    /// <summary>
    /// A page that shows the current state of playback.
    /// </summary>
    public sealed partial class NowPlayingPage : Page
    {
        private MediaPlaybackViewModel MPViewModel => App.MPViewModel;
        private SettingsViewModel SViewModel => App.SViewModel;
        private bool FullScreenRequested = false;

        // Used to check when transport controls are hiding or showing
        private DependencyPropertyWatcher<double> PlayerControlsTransformWatcher;

        // Used to handle the sidebar
        private DependencyPropertyWatcher<bool> PlayerControlsQueueWatcher;

        public NowPlayingPage()
        {
            InitializeComponent();
            TitleBar.SetTitleBarForCurrentView();
        }

        private void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            _ = ApplyVisualizer(SViewModel.VisualizerType);
        }

        private void OnMainPlayerLoaded(object sender, RoutedEventArgs e)
        {
            MainPlayer.SetMediaPlayer(MPViewModel.Player);

            var controlGrid = MainPlayer.FindDescendant<Grid>((elm) => elm.Name == "ControlPanelGrid");
            if (controlGrid != null)
            {
                var transform = (TranslateTransform)controlGrid.RenderTransform;

                PlayerControlsTransformWatcher = new(transform, TranslateTransform.YProperty);
                PlayerControlsTransformWatcher.PropertyChanged += OnPlayerControlsTransformChanged;
            }

            // Update the sidebar whenever the queue button is checked
            PlayerControlsQueueWatcher = new(PlayerControls, RiseMediaTransportControls.IsQueueButtonCheckedProperty);
            PlayerControlsQueueWatcher.PropertyChanged += OnPlayerControlsQueueToggled;
        }

        private void OnPlayerControlsQueueToggled(DependencyPropertyWatcher<bool> sender, bool newValue)
        {
            if (newValue)
            {
                _ = VisualStateManager.GoToState(this, "SidebarQueueState", true);
            }
            else
            {
                _ = VisualStateManager.GoToState(this, "SidebarHiddenState", true);
            }
        }

        private void OnPlayerControlsTransformChanged(DependencyPropertyWatcher<double> sender, double newValue)
        {
            TitleAreaTranslate.Y = -newValue;
        }

        private void OnPageUnloaded(object sender, RoutedEventArgs e)
        {
            goToMiniViewCommand = null;
            toggleFullScreenCommand = null;

            PlayerControlsTransformWatcher?.Dispose();
            PlayerControlsQueueWatcher?.Dispose();

            Bindings.StopTracking();

            MainPlayer.SetMediaPlayer(null);
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            if (e.Parameter is bool fs && fs)
                FullScreenRequested = fs;
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            if (FullScreenRequested)
                ApplicationView.GetForCurrentView().ExitFullScreenMode();
        }
    }

    // Event handlers
    public sealed partial class NowPlayingPage
    {
        [RelayCommand]
        private Task GoToMiniViewAsync()
        {
            return CompactNowPlayingPage.NavigateAsync(Frame);
        }

        [RelayCommand]
        private void ToggleFullScreen()
        {
            var view = ApplicationView.GetForCurrentView();

            if (view.IsFullScreenMode)
                view.ExitFullScreenMode();
            else
                _ = view.TryEnterFullScreenMode();
        }

        private void OnExitButtonClick(object sender, RoutedEventArgs e)
        {
            if (Frame.CanGoBack)
                Frame.GoBack();
        }

        private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
            => PlayerControls.Show();

        private bool ApplyVisualizer(int index) => index switch
        {
            1 => VisualStateManager.GoToState(this, "BloomVisualizerState", false),
            _ => VisualStateManager.GoToState(this, "NoVisualizerState", false),
        };
    }
}
