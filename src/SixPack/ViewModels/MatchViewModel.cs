using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SixPack.Core.Inventory;
using SixPack.Core.Matching;
using SixPack.Core.Options;
using SixPack.Core.Settings;
using SixPack.Services;

namespace SixPack.ViewModels;

public partial class MatchViewModel : ViewModelBase
{
  private readonly IMatchService _match;
  private readonly ISettingsStore _settings;
  private readonly IWizardNavigator _navigator;
  private readonly IDialogService _dialogs;
  private readonly IInventory _inventory;
  private IReadOnlyList<InventoryEntry> _missingEntries = [];

  public MatchViewModel(IMatchService match, ISettingsStore settings, IWizardNavigator navigator, IInventory inventory, IDialogService dialogs)
  {
    _match = match;
    _settings = settings;
    _navigator = navigator;
    _inventory = inventory;
    _dialogs = dialogs;
    Packages = MissingFileGuide.Packages.Select(note => new PackageNoteViewModel(note, SelectPackage)).ToArray();
    SelectPackage(Packages[0]);
    _match.RememberedCleared += OnRememberedCleared;
    if (inventory.IsPublished)
    {
      RequiredCount = RequiredNow();
      RingText = $"0/{RequiredCount}";
      Message = IdleMessage();
    }
  }

  public void ClearAfterOptionChange()
  {
    bool busy = IsBusy;
    bool hadResult = _showingResult;
    _resetGeneration++;
    _scan?.Cancel();
    if (hadResult || busy)
    {
      _showingResult = false;
      FoundRequired = 0;
      ShowLists = false;
      _missingEntries = [];
      Missing = [];
      OnPropertyChanged(nameof(HasMissing));
      ExportStatus = "";
      ScanDetail = "";
      CurrentFile = "";
      Message = "An option changed, so this check was cleared. Check again.";
    }

    if (_inventory.IsPublished)
    {
      RequiredCount = RequiredNow();
      RingText = $"0/{RequiredCount}";
      if (!hadResult && !busy)
      {
        Message = IdleMessage();
      }
    }
  }

  [ObservableProperty]
  [NotifyCanExecuteChangedFor(nameof(CheckCommand))]
  [NotifyCanExecuteChangedFor(nameof(ExportMissingCommand))]
  private bool _isBusy;

  [ObservableProperty]
  private string _message = "Check the files you added. Until a catalog is published, there is nothing to compare them to.";

  [ObservableProperty]
  private string _ringText = "—";

  [ObservableProperty]
  private int _foundRequired;

  [ObservableProperty]
  private int _requiredCount;

  [ObservableProperty]
  private bool _showLists;

  [ObservableProperty]
  private bool _scanIndeterminate;

  [ObservableProperty]
  private double _scanProgress;

  [ObservableProperty]
  private string _scanDetail = "";

  [ObservableProperty]
  private string _currentFile = "";

  [ObservableProperty]
  [NotifyCanExecuteChangedFor(nameof(ExportMissingCommand))]
  private IReadOnlyList<string> _missing = [];

  [ObservableProperty]
  private string _exportStatus = "";

  [ObservableProperty]
  private PackageNoteViewModel? _selectedPackage;

  public IReadOnlyList<PackageNoteViewModel> Packages { get; }

  public bool HasMissing => Missing.Count > 0;

  private CancellationTokenSource? _scan;

  private bool _showingResult;

  private int _resetGeneration;

  [RelayCommand]
  private void AddSource()
  {
    _navigator.GoTo(WizardStep.Sources);
  }

  [RelayCommand]
  private void Cancel()
  {
    _scan?.Cancel();
  }

  [RelayCommand(CanExecute = nameof(CanCheck))]
  private async Task CheckAsync()
  {
    _scan?.Dispose();
    _scan = new CancellationTokenSource();
    CancellationToken cancellationToken = _scan.Token;
    int generation = _resetGeneration;
    IsBusy = true;
    ShowLists = false;
    ExportStatus = "";
    ScanIndeterminate = true;
    ScanProgress = 0;
    ScanDetail = "Opening source…";
    CurrentFile = "";
    try
    {
      IReadOnlyList<string> sources = _settings.Sources.ToArray();
      Progress<MatchProgress> progress = new(OnProgress);
      IReadOnlySet<string> enabledOptions = _settings.EnabledOptions;
      MatchResult result = await Task.Run(() => _match.Match(sources, progress, cancellationToken, enabledOptions), cancellationToken);
      if (generation != _resetGeneration)
      {
        return;
      }

      Apply(result);
    }
    catch (OperationCanceledException)
    {
      if (generation != _resetGeneration)
      {
        return;
      }

      Message = "Check canceled.";
      ShowLists = false;
    }
    catch (InvalidOperationException ex)
    {
      Message = ex.Message;
      ShowLists = false;
    }
    catch (IOException ex)
    {
      Message = ex.Message;
      ShowLists = false;
    }
    catch (UnauthorizedAccessException ex)
    {
      Message = ex.Message;
      ShowLists = false;
    }
    finally
    {
      IsBusy = false;
      ScanIndeterminate = false;
      CurrentFile = "";
    }
  }

  private void OnProgress(MatchProgress update)
  {
    FoundRequired = update.FoundRequired;
    if (RequiredCount > 0)
    {
      RingText = $"{update.FoundRequired}/{RequiredCount}";
    }

    if (update.Total < 0)
    {
      ScanIndeterminate = true;
      ScanProgress = 0;
      ScanDetail = update.Detail;
      CurrentFile = "";
      return;
    }

    ScanIndeterminate = update.Total == 0;
    ScanProgress = update.Total == 0 ? 0 : 100d * update.Completed / update.Total;
    ScanDetail = update.Total == 0
      ? $"Checking {update.Completed:N0}"
      : $"Checking {update.Completed:N0} of {update.Total:N0}";
    CurrentFile = update.Detail;
  }

  private bool CanCheck()
  {
    return !IsBusy;
  }

  private bool CanExport()
  {
    return !IsBusy && Missing.Count > 0;
  }

  [RelayCommand(CanExecute = nameof(CanExport))]
  private async Task ExportMissingAsync()
  {
    string? path = await _dialogs.PickSaveFileAsync("Export missing files", "sixpack-missing.txt", new DialogFileType("Text", ["*.txt"]));
    if (path is null)
    {
      return;
    }

    try
    {
      string text = MissingFileGuide.Export(_missingEntries);
      await File.WriteAllTextAsync(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
      ExportStatus = $"Saved {path}";
    }
    catch (IOException ex)
    {
      ExportStatus = ex.Message;
    }
    catch (UnauthorizedAccessException ex)
    {
      ExportStatus = ex.Message;
    }
  }

  private void SelectPackage(PackageNoteViewModel package)
  {
    foreach (PackageNoteViewModel item in Packages)
    {
      item.IsSelected = ReferenceEquals(item, package);
    }

    SelectedPackage = package;
  }

  private void OnRememberedCleared(object? sender, EventArgs e)
  {
    bool busy = IsBusy;
    _resetGeneration++;
    _scan?.Cancel();
    if (!_showingResult && !busy)
    {
      return;
    }

    _showingResult = false;
    FoundRequired = 0;
    if (RequiredCount > 0)
    {
      RingText = $"0/{RequiredCount}";
    }

    ShowLists = false;
    _missingEntries = [];
    Missing = [];
    OnPropertyChanged(nameof(HasMissing));
    ExportStatus = "";
    ScanDetail = "";
    CurrentFile = "";
    Message = "A source was removed, so this check was cleared. Check again.";
  }

  private int RequiredNow()
  {
    PackageOptionSelection selection = PackageOptionSelection.For(_settings.EnabledOptions);
    int count = 0;
    foreach (InventoryEntry entry in _inventory.Entries)
    {
      if (selection.Omits(entry.RelativePath))
      {
        continue;
      }

      if (selection.Apply(entry).Required)
      {
        count++;
      }
    }

    return count;
  }

  private string IdleMessage()
  {
    return $"The catalog lists {RequiredCount:N0} required files. Add a folder, archive, disc image, or MSIX, then check.";
  }

  private void Apply(MatchResult result)
  {
    _showingResult = result.InventoryPublished && result.SourceCount > 0;
    FoundRequired = result.FoundRequiredCount;
    RequiredCount = result.RequiredCount;
    RingText = result.InventoryPublished ? $"{result.FoundRequiredCount}/{result.RequiredCount}" : "No catalog";
    if (!result.InventoryPublished)
    {
      Message = result.Message;
      ShowLists = false;
    }
    else if (result.SourceCount == 0)
    {
      Message = $"The catalog lists {result.RequiredCount:N0} required files. Add a folder, archive, disc image, or MSIX, then check.";
      ShowLists = false;
    }
    else
    {
      Message = result.Message;
      ShowLists = true;
    }
    _missingEntries = result.Missing;
    List<string> missing = new(result.Missing.Count);
    foreach (InventoryEntry entry in result.Missing)
    {
      missing.Add(entry.RelativePath);
    }

    Missing = missing;
    OnPropertyChanged(nameof(HasMissing));
  }
}
