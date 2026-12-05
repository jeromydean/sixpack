using System.Collections.ObjectModel;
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

  public ObservableCollection<string> Missing { get; } = [];

  public ObservableCollection<string> Unexpected { get; } = [];

  [RelayCommand]
  private void AddSource()
  {
    _navigator.GoTo(WizardStep.Sources);
  }

  [RelayCommand(CanExecute = nameof(CanCheck))]
  private async Task CheckAsync()
  {
    IsBusy = true;
    try
    {
      IReadOnlyList<string> sources = _settings.Sources.ToArray();
      MatchResult result = await Task.Run(() => _match.Match(sources));
      Apply(result);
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
    }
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
    Missing.Clear();
    foreach (InventoryEntry entry in result.Missing)
    {
      Missing.Add(entry.RelativePath);
    }

    Unexpected.Clear();
    foreach (string path in result.Unexpected)
    {
      Unexpected.Add(path);
    }
  }
}
