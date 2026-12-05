namespace SixPack.Services;

public sealed class WizardNavigator : IWizardNavigator
{
  public event Action<WizardStep>? GoToRequested;

  public void GoTo(WizardStep step)
  {
    GoToRequested?.Invoke(step);
  }
}
