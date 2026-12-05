using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using SixPack.Services;
using SixPack.ViewModels;
using SixPack.Views;

namespace SixPack;

public partial class App : Application
{
  private IServiceProvider? _services;

  public override void Initialize()
  {
    AvaloniaXamlLoader.Load(this);
#if DEBUG
    this.AttachDeveloperTools();
#endif
  }

  public override void OnFrameworkInitializationCompleted()
  {
    _services = AppServices.Create();
    if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
    {
      MainWindow window = new()
      {
        DataContext = _services.GetRequiredService<MainWindowViewModel>(),
      };
      _services.GetRequiredService<AvaloniaDialogService>().Attach(window);
      desktop.MainWindow = window;
    }

    base.OnFrameworkInitializationCompleted();
  }
}
