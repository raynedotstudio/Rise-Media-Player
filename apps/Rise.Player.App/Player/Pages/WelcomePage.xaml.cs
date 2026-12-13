using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Rise.App.Player.Extensions;
using Rise.App.Player.Services;
using Rise.App.Player.ViewModels;
using System;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Rise.App.Player;

public sealed partial class WelcomePage : UserControl
{
    private const double SlideDistance = 24;
    private static readonly TimeSpan StepDuration = TimeSpan.FromMilliseconds(420);
    private ExtensionsSettingsViewModel? extensions;
    private Storyboard? stepStoryboard;
    private Storyboard? logoStoryboard;

    public event EventHandler? GetStartedRequested;

    public WelcomePage()
    {
        InitializeComponent();
    }

    internal OnboardingViewModel ViewModel { get; private set; } = null!;

    // Builds the onboarding flow and loads the extension list. Must be called before the page is shown.
    internal void Initialize(PlayerViewModel model)
    {
        extensions = new ExtensionsSettingsViewModel(new ExtensionCatalogViewModel(model));
        ViewModel = new OnboardingViewModel(model, extensions);
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.LibraryFolders.CollectionChanged += OnLibraryFoldersChanged;
        ViewModel.Finished += (_, _) => GetStartedRequested?.Invoke(this, EventArgs.Empty);
        Bindings.Update();
        extensions.Run(extensions.RefreshAsync);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OnboardingViewModel.CurrentStep)) PlayStepTransition();
    }

    private void OnLibraryFoldersChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        Bindings.Update();

    // Fades and slides the new step in as one smooth motion. Any running step animation is stopped first so transitions never overlap.
    private void PlayStepTransition()
    {
        var panel = ViewModel.CurrentStep switch
        {
            OnboardingStep.Welcome => WelcomePanel,
            OnboardingStep.AddMedia => AddMediaPanel,
            OnboardingStep.KeySettings => KeySettingsPanel,
            OnboardingStep.Extensions => ExtensionsPanel,
            _ => DonePanel,
        };
        stepStoryboard?.Stop();
        var transform = panel.RenderTransform as TranslateTransform ?? new TranslateTransform();
        panel.RenderTransform = transform;
        panel.Opacity = 0;
        transform.Y = SlideDistance;

        stepStoryboard = new Storyboard();
        stepStoryboard.Children.Add(CreateAnimation(panel, "Opacity", 0, 1));
        stepStoryboard.Children.Add(CreateAnimation(transform, nameof(TranslateTransform.Y), SlideDistance, 0));
        stepStoryboard.Begin();

        if (ViewModel.CurrentStep == OnboardingStep.Welcome) PulseLogo();
    }

    // Slow, subtle breathing on the logo. It runs only on the welcome step.
    private void PulseLogo()
    {
        logoStoryboard?.Stop();
        var scale = WelcomeLogo.RenderTransform as ScaleTransform ?? new ScaleTransform { CenterX = 44, CenterY = 44 };
        WelcomeLogo.RenderTransform = scale;
        logoStoryboard = new Storyboard { RepeatBehavior = RepeatBehavior.Forever, AutoReverse = true };
        logoStoryboard.Children.Add(CreateAnimation(scale, nameof(ScaleTransform.ScaleX), 1, 1.04, duration: TimeSpan.FromMilliseconds(2400), easing: new SineEase { EasingMode = EasingMode.EaseInOut }));
        logoStoryboard.Children.Add(CreateAnimation(scale, nameof(ScaleTransform.ScaleY), 1, 1.04, duration: TimeSpan.FromMilliseconds(2400), easing: new SineEase { EasingMode = EasingMode.EaseInOut }));
        logoStoryboard.Begin();
    }

    private static DoubleAnimation CreateAnimation(DependencyObject target, string propertyName, double from, double to, TimeSpan? duration = null, EasingFunctionBase? easing = null)
    {
        var animation = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = duration ?? StepDuration,
            EasingFunction = easing ?? new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, propertyName);
        return animation;
    }

    private void OnInstallExtensionRequested(object? sender, ExtensionListItem item)
    {
        if (extensions is null) return;
        extensions.Run(async () =>
        {
            if (!await ExtensionDialogs.ConfirmInstallAsync(XamlRoot, item.Name, item.CatalogEntry!.Version)) return;
            await extensions.InstallAsync(item);
        });
    }
}