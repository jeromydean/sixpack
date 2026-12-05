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
    SourcesViewModel sources,
    MatchViewModel match,
    CertificateViewModel certificate,
    BuildViewModel build,
    InstallViewModel install)
  {
    Welcome = welcome;
    Sources = sources;
    Match = match;
    Certificate = certificate;
    Build = build;
    Install = install;
    _pages =
    [
      welcome,
      sources,
      match,
      certificate,
      build,
      install,
    ];
    Steps =
    [
      new WizardStepItem(WizardStep.Welcome, 1, "Welcome", "#4EB4F0", PackIconMaterialKind.HomeOutline, Select),
      new WizardStepItem(WizardStep.Sources, 2, "Sources", "#7C5CBF", PackIconMaterialKind.FolderMultipleOutline, Select),
      new WizardStepItem(WizardStep.Match, 3, "Match", "#2F8FD6", PackIconMaterialKind.FileSearchOutline, Select),
      new WizardStepItem(WizardStep.Certificate, 4, "Certificate", "#3E9B4F", PackIconMaterialKind.CertificateOutline, Select),
      new WizardStepItem(WizardStep.Build, 5, "Build", "#E8872E", PackIconMaterialKind.PackageVariantClosed, Select),
      new WizardStepItem(WizardStep.Install, 6, "Install", "#E2B43A", PackIconMaterialKind.Download, Select),
    ];
    navigator.GoToRequested += Select;
    Select(WizardStep.Welcome);
  }

  public WelcomeViewModel Welcome { get; }

  public SourcesViewModel Sources { get; }

  public MatchViewModel Match { get; }

  public CertificateViewModel Certificate { get; }

  public BuildViewModel Build { get; }

  public InstallViewModel Install { get; }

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
