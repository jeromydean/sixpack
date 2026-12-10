using CommunityToolkit.Mvvm.ComponentModel;
using SixPack.Core.Options;

namespace SixPack.ViewModels;

public partial class OptionChoiceViewModel : ObservableObject
{
  private readonly Action _onChanged;

  public OptionChoiceViewModel(PackageOption option, bool selected, Action onChanged)
  {
    Id = option.Id;
    Title = option.Title;
    Detail = option.Detail;
    SwitchLabel = option.SwitchLabel;
    _onChanged = onChanged;
    _selected = selected;
  }

  public string Id { get; }

  public string Title { get; }

  public string Detail { get; }

  public string SwitchLabel { get; }

  [ObservableProperty]
  private bool _selected;

  partial void OnSelectedChanged(bool value)
  {
    _onChanged();
  }
}
