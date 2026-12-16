using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Rise.App.Player.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;

namespace Rise.App.Player.ViewModels;

// Drives the first-run onboarding steps and holds the key-setting choices until the user finishes.
internal sealed partial class OnboardingViewModel : ObservableObject
{
    private readonly PlayerViewModel player;
    private readonly PlayerSettingsStore settings = PlayerSettingsStore.Instance;
    private bool finished;

    public OnboardingViewModel(PlayerViewModel player, ExtensionsSettingsViewModel extensions)
    {
        this.player = player;
        Extensions = extensions;
        selectedTheme = settings.Theme;
        adaptiveAppTheme = settings.AdaptiveAppTheme;
        autoResume = settings.LoadAutoResume();
        noticeAtBottom = settings.NoticeAtBottom;
        crossfadeEnabled = settings.CrossfadeEnabled;
        crossfadeSeconds = settings.CrossfadeSeconds;
        startInContentHub = settings.StartInContentHub;
    }

    public int MinCrossfadeSeconds => settings.MinCrossfadeSeconds;

    public int MaxCrossfadeSeconds => settings.MaxCrossfadeSeconds;

    // Extension list for the Extensions step. Installs and removals go through the shared catalogue.
    public ExtensionsSettingsViewModel Extensions { get; }

    // Library folders shown under the add button. Shared with the library settings page.
    public ObservableCollection<LibraryFolderItem> LibraryFolders => player.LibraryFolders;

    public static IReadOnlyList<OnboardingStep> Steps { get; } =
    [
        OnboardingStep.Welcome,
        OnboardingStep.AddMedia,
        OnboardingStep.KeySettings,
        OnboardingStep.Extensions,
        OnboardingStep.Done,
    ];

    [ObservableProperty]
    private int stepIndex;

    public OnboardingStep CurrentStep => Steps[StepIndex];

    public bool CanGoBack => StepIndex > 0;

    public bool IsLastStep => StepIndex == Steps.Count - 1;

    // Shown from the first step so the bar reads as a started setup rather than an empty one.
    private const double InitialProgress = 5;

    // Progress as a 0-100 value for the progress bar.
    public double Progress => Steps.Count <= 1 ? 100 : InitialProgress + StepIndex * (100.0 - InitialProgress) / (Steps.Count - 1);

    [ObservableProperty]
    private ElementTheme selectedTheme;

    // Bridges the theme picker's string tag to SelectedTheme.
    public string SelectedThemeTag
    {
        get => SelectedTheme.ToString();
        set
        {
            if (Enum.TryParse<ElementTheme>(value, out var theme)) SelectedTheme = theme;
        }
    }

    [ObservableProperty]
    private bool adaptiveAppTheme;

    [ObservableProperty]
    private bool autoResume;

    [ObservableProperty]
    private bool noticeAtBottom;

    [ObservableProperty]
    private bool crossfadeEnabled;

    [ObservableProperty]
    private int crossfadeSeconds;

    [ObservableProperty]
    private bool startInContentHub;

    public Visibility WelcomeVisibility => VisibilityFor(OnboardingStep.Welcome);
    public Visibility AddMediaVisibility => VisibilityFor(OnboardingStep.AddMedia);
    public Visibility KeySettingsVisibility => VisibilityFor(OnboardingStep.KeySettings);
    public Visibility ExtensionsVisibility => VisibilityFor(OnboardingStep.Extensions);
    public Visibility DoneVisibility => VisibilityFor(OnboardingStep.Done);
    public Visibility NoLibraryFoldersVisibility => LibraryFolders.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility BackVisibility => CanGoBack ? Visibility.Visible : Visibility.Collapsed;
    public Visibility NextVisibility => IsLastStep ? Visibility.Collapsed : Visibility.Visible;
    public Visibility FinishVisibility => IsLastStep ? Visibility.Visible : Visibility.Collapsed;

    partial void OnStepIndexChanged(int value)
    {
        OnPropertyChanged(nameof(CurrentStep));
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(IsLastStep));
        OnPropertyChanged(nameof(Progress));
        OnPropertyChanged(nameof(WelcomeVisibility));
        OnPropertyChanged(nameof(AddMediaVisibility));
        OnPropertyChanged(nameof(KeySettingsVisibility));
        OnPropertyChanged(nameof(ExtensionsVisibility));
        OnPropertyChanged(nameof(DoneVisibility));
        OnPropertyChanged(nameof(BackVisibility));
        OnPropertyChanged(nameof(NextVisibility));
        OnPropertyChanged(nameof(FinishVisibility));
    }

    private Visibility VisibilityFor(OnboardingStep step) => CurrentStep == step ? Visibility.Visible : Visibility.Collapsed;

    [RelayCommand]
    private void Next()
    {
        if (StepIndex < Steps.Count - 1) StepIndex++;
    }

    [RelayCommand]
    private void Back()
    {
        if (StepIndex > 0) StepIndex--;
    }

    // Raised once when onboarding ends, from Finish or Skip.
    public event EventHandler? Finished;

    // Saves the key-setting choices and marks onboarding as seen. Used by Finish and Skip.
    [RelayCommand]
    private void Finish()
    {
        if (finished) return;
        finished = true;
        settings.Theme = selectedTheme;
        settings.AdaptiveAppTheme = adaptiveAppTheme;
        settings.SaveAutoResume(autoResume);
        settings.NoticeAtBottom = noticeAtBottom;
        settings.CrossfadeEnabled = crossfadeEnabled;
        settings.CrossfadeSeconds = crossfadeSeconds;
        settings.StartInContentHub = startInContentHub;
        settings.SaveHasSeenWelcome();
        player.ApplyCrossfadeSettings();
        Finished?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    public Task AddLibraryFolderAsync() => player.AddLibraryFolderAsync();

    [RelayCommand]
    private Task RemoveLibraryFolderAsync(LibraryFolderItem? folder) => player.RemoveLibraryFolderAsync(folder);
}

internal enum OnboardingStep
{
    Welcome,
    AddMedia,
    KeySettings,
    Extensions,
    Done,
}