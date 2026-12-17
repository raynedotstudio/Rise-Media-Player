using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Rise.App.Player.Services;
using Rise.App.Player.ViewModels;
using System;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Rise.App.Player;

public sealed partial class WelcomePage : UserControl
{
    private const double SlideDistance = 26;
    private static readonly TimeSpan StepDuration = TimeSpan.FromMilliseconds(340);
    private PlayerViewModel? player;
    private Action<ElementTheme>? themeChanged;
    private SettingsView? settingsView;
    private Storyboard? stepStoryboard;
    private Storyboard? logoStoryboard;
    private Storyboard? doneStoryboard;
    private Storyboard? progressStoryboard;
    private int previousStepIndex = -1;
    private bool initializedAnimations;

    public event EventHandler? GetStartedRequested;

    public WelcomePage()
    {
        InitializeComponent();
        BuildStepDots();
        Loaded += OnLoaded;
    }

    internal OnboardingViewModel ViewModel { get; private set; } = null!;

    // Builds the onboarding flow. Must be called before the page is shown.
    internal void Initialize(PlayerViewModel model, Action<ElementTheme> onThemeChanged)
    {
        player = model;
        themeChanged = onThemeChanged;
        ViewModel = new OnboardingViewModel(model);
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.LibraryFolders.CollectionChanged += OnLibraryFoldersChanged;
        ViewModel.Finished += (_, _) => GetStartedRequested?.Invoke(this, EventArgs.Empty);
        Bindings.Update();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (ViewModel is null || initializedAnimations) return;
        initializedAnimations = true;
        previousStepIndex = ViewModel.StepIndex;
        UpdateStepChrome(animateProgress: false);
        AnimateCurrentPanel(forward: true);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OnboardingViewModel.CurrentStep)) PlayStepTransition();
    }

    private void OnLibraryFoldersChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        Bindings.Update();

    private void BuildStepDots()
    {
        StepDots.Children.Clear();
        for (var i = 0; i < OnboardingViewModel.Steps.Count; i++)
            StepDots.Children.Add(new Microsoft.UI.Xaml.Shapes.Rectangle { Width = 12, Height = 4, RadiusX = 2, RadiusY = 2 });
    }

    private void UpdateStepChrome(bool animateProgress)
    {
        if (ViewModel is null) return;
        var current = ViewModel.StepIndex;
        var activeBrush = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        var idleBrush = (Brush)Application.Current.Resources["ControlStrongStrokeColorDefaultBrush"];
        for (var i = 0; i < StepDots.Children.Count; i++)
        {
            if (StepDots.Children[i] is not Microsoft.UI.Xaml.Shapes.Rectangle dot) continue;
            dot.Fill = i == current ? activeBrush : idleBrush;
            dot.Opacity = i <= current ? 1 : 0.45;
            dot.Width = i == current ? 22 : 10;
        }

        AnimateProgress(animateProgress);
    }

    private void AnimateProgress(bool animate)
    {
        var target = ViewModel.Progress;
        progressStoryboard?.Stop();
        progressStoryboard = null;
        if (!animate)
        {
            StepProgress.Value = target;
            return;
        }
        var from = double.IsNaN(StepProgress.Value) ? 0 : StepProgress.Value;
        var animation = new DoubleAnimation
        {
            From = from,
            To = target,
            Duration = StepDuration,
            EnableDependentAnimation = true,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        progressStoryboard = new Storyboard();
        progressStoryboard.Children.Add(animation);
        Storyboard.SetTarget(animation, StepProgress);
        Storyboard.SetTargetProperty(animation, "Value");
        progressStoryboard.Begin();
    }

    // Fades and slides the new step in the direction of travel. Any running step animation is stopped first.
    private void PlayStepTransition()
    {
        if (ViewModel is null) return;
        var forward = ViewModel.StepIndex >= previousStepIndex;
        previousStepIndex = ViewModel.StepIndex;
        UpdateStepChrome(animateProgress: true);
        AnimateCurrentPanel(forward);
    }

    private FrameworkElement EnsureSettingsView()
    {
        if (settingsView is null && player is not null)
        {
            settingsView = new SettingsView(player, theme => themeChanged?.Invoke(theme));
            SettingsHost.Content = settingsView;
        }
        return SettingsPanel;
    }

    private void AnimateCurrentPanel(bool forward)
    {
        var step = ViewModel.CurrentStep;
        WelcomeScroll.Visibility = step == OnboardingStep.Welcome ? Visibility.Visible : Visibility.Collapsed;
        DoneScroll.Visibility = step == OnboardingStep.Done ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = step == OnboardingStep.Settings ? Visibility.Visible : Visibility.Collapsed;
        if (step == OnboardingStep.Settings)
        {
            EnsureSettingsView();
            if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled) { SettingsPanel.Opacity = 1; return; }
            SettingsPanel.Opacity = 0;
            stepStoryboard?.Stop();
            stepStoryboard = new Storyboard();
            stepStoryboard.Children.Add(CreateAnimation(SettingsPanel, "Opacity", 0, 1));
            stepStoryboard.Begin();
            StopLogo();
            StopDoneIcon();
            return;
        }

        var panel = step == OnboardingStep.Welcome ? WelcomePanel : (FrameworkElement)DonePanel;
        stepStoryboard?.Stop();
        var offset = forward ? SlideDistance : -SlideDistance;
        var transform = panel.RenderTransform as TranslateTransform ?? new TranslateTransform();
        panel.RenderTransform = transform;
        panel.Opacity = 0;
        transform.Y = offset;

        if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
        {
            panel.Opacity = 1;
            transform.Y = 0;
        }
        else
        {
            stepStoryboard = new Storyboard();
            stepStoryboard.Children.Add(CreateAnimation(panel, "Opacity", 0, 1));
            stepStoryboard.Children.Add(CreateAnimation(transform, nameof(TranslateTransform.Y), offset, 0));
            stepStoryboard.Begin();
        }

        if (step == OnboardingStep.Welcome) PulseLogo();
        else StopLogo();

        if (step == OnboardingStep.Done) BounceDoneIcon();
        else StopDoneIcon();
    }

    // Slow, subtle breathing on the logo. It runs only on the welcome step.
    private void PulseLogo()
    {
        logoStoryboard?.Stop();
        var scale = WelcomeLogo.RenderTransform as ScaleTransform ?? new ScaleTransform { CenterX = 44, CenterY = 44 };
        WelcomeLogo.RenderTransform = scale;
        if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled) return;
        logoStoryboard = new Storyboard { RepeatBehavior = RepeatBehavior.Forever, AutoReverse = true };
        logoStoryboard.Children.Add(CreateAnimation(scale, nameof(ScaleTransform.ScaleX), 1, 1.04, duration: TimeSpan.FromMilliseconds(2400), easing: new SineEase { EasingMode = EasingMode.EaseInOut }));
        logoStoryboard.Children.Add(CreateAnimation(scale, nameof(ScaleTransform.ScaleY), 1, 1.04, duration: TimeSpan.FromMilliseconds(2400), easing: new SineEase { EasingMode = EasingMode.EaseInOut }));
        logoStoryboard.Begin();
    }

    private void StopLogo()
    {
        logoStoryboard?.Stop();
        logoStoryboard = null;
        if (WelcomeLogo.RenderTransform is ScaleTransform scale)
        {
            scale.ScaleX = 1;
            scale.ScaleY = 1;
        }
    }

    // A small pop on the completion badge makes finishing setup feel rewarding.
    private void BounceDoneIcon()
    {
        doneStoryboard?.Stop();
        var scale = DoneIcon.RenderTransform as CompositeTransform ?? new CompositeTransform { CenterX = 28, CenterY = 28 };
        DoneIcon.RenderTransform = scale;
        if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
        {
            scale.ScaleX = scale.ScaleY = 1;
            return;
        }
        scale.ScaleX = scale.ScaleY = 0.7;
        doneStoryboard = new Storyboard();
        var x = new DoubleAnimation { From = 0.7, To = 1, Duration = TimeSpan.FromMilliseconds(460), EasingFunction = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut } };
        var y = new DoubleAnimation { From = 0.7, To = 1, Duration = TimeSpan.FromMilliseconds(460), EasingFunction = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut } };
        Storyboard.SetTarget(x, scale);
        Storyboard.SetTargetProperty(x, nameof(CompositeTransform.ScaleX));
        Storyboard.SetTarget(y, scale);
        Storyboard.SetTargetProperty(y, nameof(CompositeTransform.ScaleY));
        doneStoryboard.Children.Add(x);
        doneStoryboard.Children.Add(y);
        doneStoryboard.Begin();
    }

    private void StopDoneIcon()
    {
        doneStoryboard?.Stop();
        doneStoryboard = null;
        if (DoneIcon.RenderTransform is CompositeTransform scale)
        {
            scale.ScaleX = 1;
            scale.ScaleY = 1;
        }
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
}
