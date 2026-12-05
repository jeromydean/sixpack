namespace SixPack.Services;

public sealed record DialogFileType(string Name, IReadOnlyList<string> Patterns);

public interface IDialogService
{
  Task<string?> PickFolderAsync(string title);

  Task<IReadOnlyList<string>> PickFilesAsync(string title, IReadOnlyList<DialogFileType> types);

  Task<string?> PickSaveFileAsync(string title, string suggestedName, DialogFileType type);

  Task ShowPackageReadyAsync(string packagePath, bool signed);
}
