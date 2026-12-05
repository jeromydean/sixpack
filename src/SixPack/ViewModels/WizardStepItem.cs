using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SixPack.Services;

namespace SixPack.ViewModels;

public partial class WizardStepItem : ViewModelBase
{
  public WizardStepItem(WizardStep step, int number, string title, string accent, Action<WizardStep> select)
  {
    Step = step;
    Number = number;
    Title = title;
    Accent = new SolidColorBrush(Color.Parse(accent));
    SelectCommand = new RelayCommand(() => select(step));
  }

  public WizardStep Step { get; }

  public int Number { get; }

  public string Title { get; }

  public IBrush Accent { get; }

  public IRelayCommand SelectCommand { get; }

  [ObservableProperty]
  private bool _isSelected;
}
