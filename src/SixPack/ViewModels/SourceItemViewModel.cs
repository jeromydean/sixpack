using CommunityToolkit.Mvvm.Input;
using IconPacks.Avalonia.Material;

namespace SixPack.ViewModels;

public partial class SourceItemViewModel : ViewModelBase
{
  public SourceItemViewModel(string path, string format, Action<SourceItemViewModel> remove)
  {
    Path = path;
    Format = format;
    Icon = IconFor(format);
    RemoveCommand = new RelayCommand(() => remove(this));
  }

  public string Path { get; }

  public string Format { get; }

  public PackIconMaterialKind Icon { get; }

  public IRelayCommand RemoveCommand { get; }

  private static PackIconMaterialKind IconFor(string format)
  {
    return format switch
    {
      "Folder" => PackIconMaterialKind.FolderOutline,
      "Zip" or "GZip" or "BZip2" or "XZ" or "Tar" => PackIconMaterialKind.ZipBoxOutline,
      "7z" or "RAR" or "Cabinet" or "WIM" => PackIconMaterialKind.ArchiveOutline,
      "ISO" or "Disc image" => PackIconMaterialKind.Disc,
      "Installer" or "MSIX" or "AppX" or "MSIX bundle" or "AppX bundle" => PackIconMaterialKind.PackageVariant,
      "Self-extractor" => PackIconMaterialKind.ApplicationExport,
      "Missing" => PackIconMaterialKind.AlertCircleOutline,
      _ => PackIconMaterialKind.FileOutline,
    };
  }
}
