using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SixPack.Core.Matching;
using SixPack.Core.Settings;
using SixPack.Core.Sources;
using SixPack.Services;

namespace SixPack.ViewModels;

public partial class SourcesViewModel : ViewModelBase
{
  private static readonly DialogFileType[] ArchiveTypes =
  [
    new DialogFileType("Archives and disc images", ["*.zip", "*.7z", "*.iso", "*.msix", "*.appx", "*.msixbundle", "*.appxbundle", "*.rar", "*.cab", "*.cab1", "*.cab2", "*.msi", "*.msm", "*.exe", "*.tar", "*.gz", "*.tgz", "*.bz2", "*.xz", "*.wim", "*.z"]),
    new DialogFileType("All files", ["*.*"]),
  ];

  private readonly ISettingsStore _settings;
  private readonly ISourceOpener _opener;
  private readonly IDialogService _dialogs;
  private readonly IMatchService _match;

  public SourcesViewModel(ISettingsStore settings, ISourceOpener opener, IDialogService dialogs, IMatchService match)
  {
    _settings = settings;
    _opener = opener;
    _dialogs = dialogs;
    _match = match;
    foreach (string path in settings.Sources)
    {
      Items.Add(CreateItem(path));
    }
  }

  public ObservableCollection<SourceItemViewModel> Items { get; } = [];

  public bool HasSources => Items.Count > 0;

  [ObservableProperty]
  private string _status = "";

  [RelayCommand]
  private async Task AddFolderAsync()
  {
    string? path = await _dialogs.PickFolderAsync("Add a source folder");
    if (path is null)
    {
      return;
    }

    AddPath(path);
  }

  [RelayCommand]
  private async Task AddArchiveAsync()
  {
    IReadOnlyList<string> paths = await _dialogs.PickFilesAsync("Add an archive, disc image, or MSIX", ArchiveTypes);
    if (paths.Count == 0)
    {
      Status = "Choose a file on this computer.";
      return;
    }

    foreach (string path in paths)
    {
      AddPath(path);
    }
  }

  private void AddPath(string path)
  {
    if (Items.Any(item => string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase)))
    {
      Status = "That source is already in the list.";
      return;
    }

    Items.Add(CreateItem(path));
    Save();
    Status = "";
    OnPropertyChanged(nameof(HasSources));
  }

  private void Remove(SourceItemViewModel item)
  {
    Items.Remove(item);
    Save();
    OnPropertyChanged(nameof(HasSources));
    _match.ClearRemembered();
  }

  private SourceItemViewModel CreateItem(string path)
  {
    SourceDescription description = _opener.Describe(path);
    return new SourceItemViewModel(path, description.Format, Remove);
  }

  private void Save()
  {
    try
    {
      _settings.SaveSources(Items.Select(item => item.Path).ToArray());
    }
    catch (IOException ex)
    {
      Status = ex.Message;
    }
    catch (UnauthorizedAccessException ex)
    {
      Status = ex.Message;
    }
  }
}
