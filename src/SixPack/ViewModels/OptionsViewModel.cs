using SixPack.Core.Options;
using SixPack.Core.Settings;

namespace SixPack.ViewModels;

public class OptionsViewModel : ViewModelBase
{
  private readonly ISettingsStore _settings;
  private readonly MatchViewModel _match;

  public OptionsViewModel(ISettingsStore settings, MatchViewModel match)
  {
    _settings = settings;
    _match = match;
    HashSet<string> enabled = new(settings.EnabledOptions, StringComparer.OrdinalIgnoreCase);
    List<OptionChoiceViewModel> choices = [];
    foreach (PackageOption option in PackageOptions.All)
    {
      choices.Add(new OptionChoiceViewModel(option, enabled.Contains(option.Id), Save));
    }

    Choices = choices;
  }

  public IReadOnlyList<OptionChoiceViewModel> Choices { get; }

  private void Save()
  {
    List<string> ids = [];
    foreach (OptionChoiceViewModel item in Choices)
    {
      if (item.Selected)
      {
        ids.Add(item.Id);
      }
    }

    _settings.SaveEnabledOptions(ids);
    _match.ClearAfterOptionChange();
  }
}
