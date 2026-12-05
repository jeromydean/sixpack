using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IconPacks.Avalonia.Material;
using SixPack.Core.Matching;

namespace SixPack.ViewModels;

public partial class PackageNoteViewModel : ObservableObject
{
  private readonly Action<PackageNoteViewModel> _select;

  public PackageNoteViewModel(PackageNote note, Action<PackageNoteViewModel> select)
  {
    Note = note;
    _select = select;
  }

  public PackageNote Note { get; }

  public string Label => Note.Label;

  public PackIconMaterialKind Icon => Note.Label switch
  {
    "KB" => PackIconMaterialKind.ShieldOutline,
    "Wheel" => PackIconMaterialKind.Mouse,
    _ => PackIconMaterialKind.Update,
  };

  public string FileName => Note.FileName;

  public string Summary => Note.Summary;

  public string Detail => Note.Detail;

  [ObservableProperty]
  private bool _isSelected;

  [RelayCommand]
  private void Select()
  {
    _select(this);
  }
}
