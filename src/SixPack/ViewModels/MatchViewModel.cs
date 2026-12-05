using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SixPack.Core.Inventory;
using SixPack.Core.Matching;
using SixPack.Core.Settings;
using SixPack.Services;

namespace SixPack.ViewModels;

public partial class MatchViewModel : ViewModelBase
{
  private readonly IMatchService _match;
  private readonly ISettingsStore _settings;
  private readonly IWizardNavigator _navigator;

  public MatchViewModel(IMatchService match, ISettingsStore settings, IWizardNavigator navigator, IInventory inventory)
  {
    _match = match;
    _settings = settings;
    _navigator = navigator;
    if (inventory.IsPublished)
    {
      RequiredCount = inventory.Entries.Count(entry => entry.Required);
      RingText = $"0/{RequiredCount}";
      Message = $"The catalog lists {RequiredCount:N0} required files. Add a folder, archive, or disc image, then check.";
    }
  }

  [ObservableProperty]
  [NotifyCanExecuteChangedFor(nameof(CheckCommand))]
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
  private IReadOnlyList<string> _missing = [];

  [ObservableProperty]
  private IReadOnlyList<string> _unexpected = [];

  private CancellationTokenSource? _scan;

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
    IsBusy = true;
    ShowLists = false;
    ScanIndeterminate = true;
    ScanProgress = 0;
    ScanDetail = "Opening source…";
    CurrentFile = "";
    try
    {
      IReadOnlyList<string> sources = _settings.Sources.ToArray();
      Progress<MatchProgress> progress = new(OnProgress);
      MatchResult result = await Task.Run(() => _match.Match(sources, progress, cancellationToken), cancellationToken);
      Apply(result);
    }
    catch (OperationCanceledException)
    {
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

  private void Apply(MatchResult result)
  {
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
      Message = $"The catalog lists {result.RequiredCount:N0} required files. Add a folder, archive, or disc image, then check.";
      ShowLists = false;
    }
    else
    {
      Message = result.Message;
      ShowLists = true;
    }
    List<string> missing = new(result.Missing.Count);
    foreach (InventoryEntry entry in result.Missing)
    {
      missing.Add(entry.RelativePath);
    }

    Missing = missing;
    Unexpected = result.Unexpected.ToArray();
  }
}
