using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IconPacks.Avalonia.Material;
using SixPack.Services;

namespace SixPack.ViewModels;

public partial class WizardStepItem : ViewModelBase
{
  public WizardStepItem(WizardStep step, int number, string title, string accent, PackIconMaterialKind icon, Action<WizardStep> select)
  {
    Step = step;
    Number = number;
    Title = title;
    Icon = icon;
    Accent = new SolidColorBrush(Color.Parse(accent));
    SelectCommand = new RelayCommand(() => select(step));
  }

  public WizardStep Step { get; }

  public int Number { get; }

  public string Title { get; }

  public PackIconMaterialKind Icon { get; }

  public IBrush Accent { get; }

  public IRelayCommand SelectCommand { get; }

  [ObservableProperty]
  private bool _isSelected;
}
