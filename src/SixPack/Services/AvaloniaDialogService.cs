using Avalonia.Controls;
using Avalonia.Platform.Storage;
using SixPack.Views;

namespace SixPack.Services;

public sealed class AvaloniaDialogService : IDialogService
{
  private Window? _window;

  public void Attach(Window window)
  {
    _window = window;
  }

  public async Task<string?> PickFolderAsync(string title)
  {
    IReadOnlyList<IStorageFolder> folders = await RequireWindow().StorageProvider.OpenFolderPickerAsync(
      new FolderPickerOpenOptions
      {
        Title = title,
        AllowMultiple = false,
      });
    return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
  }

  public async Task<IReadOnlyList<string>> PickFilesAsync(string title, IReadOnlyList<DialogFileType> types)
  {
    IReadOnlyList<IStorageFile> files = await RequireWindow().StorageProvider.OpenFilePickerAsync(
      new FilePickerOpenOptions
      {
        Title = title,
        AllowMultiple = true,
        FileTypeFilter = ToFileTypes(types),
      });
    List<string> paths = [];
    foreach (IStorageFile file in files)
    {
      string? path = file.TryGetLocalPath();
      if (path is not null)
      {
        paths.Add(path);
      }
    }

    return paths;
  }

  public async Task<string?> PickSaveFileAsync(string title, string suggestedName, DialogFileType type)
  {
    IStorageFile? file = await RequireWindow().StorageProvider.SaveFilePickerAsync(
      new FilePickerSaveOptions
      {
        Title = title,
        SuggestedFileName = suggestedName,
        DefaultExtension = ExtensionOf(suggestedName),
        FileTypeChoices = ToFileTypes([type]),
      });
    return file?.TryGetLocalPath();
  }

  public async Task ShowPackageReadyAsync(string packagePath, bool signed)
  {
    PackageReadyWindow window = new();
    window.SetPackage(packagePath, signed);
    await window.ShowDialog(RequireWindow());
  }

  private Window RequireWindow()
  {
    if (_window is null)
    {
      throw new InvalidOperationException("The window is not ready.");
    }

    return _window;
  }

  private static string ExtensionOf(string suggestedName)
  {
    string extension = Path.GetExtension(suggestedName).TrimStart('.');
    return extension.Length == 0 ? "txt" : extension;
  }

  private static List<FilePickerFileType> ToFileTypes(IReadOnlyList<DialogFileType> types)
  {
    List<FilePickerFileType> result = [];
    foreach (DialogFileType type in types)
    {
      result.Add(new FilePickerFileType(type.Name)
      {
        Patterns = type.Patterns.ToList(),
      });
    }

    return result;
  }
}
