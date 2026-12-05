using CommunityToolkit.Mvvm.Input;

namespace SixPack.ViewModels;

public partial class SourceItemViewModel : ViewModelBase
{
  public SourceItemViewModel(string path, string format, Action<SourceItemViewModel> remove)
  {
    Path = path;
    Format = format;
    RemoveCommand = new RelayCommand(() => remove(this));
  }

  public string Path { get; }

  public string Format { get; }

  public IRelayCommand RemoveCommand { get; }
}
