using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IconPacks.Avalonia.Material;
using SixPack.Services;

namespace SixPack.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
  private readonly IReadOnlyList<object> _pages;

  public MainWindowViewModel(
    IWizardNavigator navigator,
    WelcomeViewModel welcome,
    OptionsViewModel options,
    SourcesViewModel sources,
    MatchViewModel match,
    CertificateViewModel certificate,
    BuildViewModel build)
  {
    Welcome = welcome;
    Options = options;
    Sources = sources;
    Match = match;
    Certificate = certificate;
    Build = build;
    _pages =
    [
      welcome,
      options,
      sources,
      match,
      certificate,
      build,
    ];
    Steps =
    [
      new WizardStepItem(WizardStep.Welcome, 1, "Welcome", "#4EB4F0", PackIconMaterialKind.HomeOutline, Select),
      new WizardStepItem(WizardStep.Options, 2, "Options", "#E2B43A", PackIconMaterialKind.CogOutline, Select),
      new WizardStepItem(WizardStep.Sources, 3, "Sources", "#7C5CBF", PackIconMaterialKind.FolderMultipleOutline, Select),
      new WizardStepItem(WizardStep.Match, 4, "Match", "#2F8FD6", PackIconMaterialKind.FileSearchOutline, Select),
      new WizardStepItem(WizardStep.Certificate, 5, "Certificate", "#3E9B4F", PackIconMaterialKind.CertificateOutline, Select),
      new WizardStepItem(WizardStep.Build, 6, "Build", "#E8872E", PackIconMaterialKind.PackageVariantClosed, Select),
    ];
    navigator.GoToRequested += Select;
    Select(WizardStep.Welcome);
  }

  public WelcomeViewModel Welcome { get; }

  public OptionsViewModel Options { get; }

  public SourcesViewModel Sources { get; }

  public MatchViewModel Match { get; }

  public CertificateViewModel Certificate { get; }

  public BuildViewModel Build { get; }

  public IReadOnlyList<WizardStepItem> Steps { get; }

  public object CurrentPage => _pages[CurrentIndex];

  public bool IsFirst => CurrentIndex == 0;

  public bool IsLast => CurrentIndex == _pages.Count - 1;

  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(CurrentPage))]
  [NotifyPropertyChangedFor(nameof(IsFirst))]
  [NotifyPropertyChangedFor(nameof(IsLast))]
  [NotifyCanExecuteChangedFor(nameof(BackCommand))]
  [NotifyCanExecuteChangedFor(nameof(NextCommand))]
  private int _currentIndex;

  [RelayCommand(CanExecute = nameof(CanGoBack))]
  private void Back()
  {
    Select((WizardStep)(CurrentIndex - 1));
  }

  [RelayCommand(CanExecute = nameof(CanGoNext))]
  private void Next()
  {
    Select((WizardStep)(CurrentIndex + 1));
  }

  private bool CanGoBack()
  {
    return !IsFirst;
  }

  private bool CanGoNext()
  {
    return !IsLast;
  }

  private void Select(WizardStep step)
  {
    CurrentIndex = (int)step;
    for (int i = 0; i < Steps.Count; i++)
    {
      Steps[i].IsSelected = i == CurrentIndex;
    }
  }
}
