namespace SixPack.Services;

public interface IWizardNavigator
{
  event Action<WizardStep>? GoToRequested;

  void GoTo(WizardStep step);
}
