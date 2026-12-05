using Microsoft.Extensions.DependencyInjection;
using SixPack.Core.Certificates;
using SixPack.Core.Hashing;
using SixPack.Core.Inventory;
using SixPack.Core.Matching;
using SixPack.Core.Packaging;
using SixPack.Core.Settings;
using SixPack.Sources.SevenZip;
using SixPack.ViewModels;

namespace SixPack.Services;

public static class AppServices
{
  public static IServiceProvider Create()
  {
    ServiceCollection services = new();
    string settingsPath = Path.Combine(
      Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
      "SixPack",
      "settings.json");
    services.AddSingleton<ISettingsStore>(_ => new JsonSettingsStore(settingsPath));
    services.AddSingleton<IFileHasher, Sha256FileHasher>();
    services.AddSingleton<IInventory, CatalogInventory>();
    services.AddSingleton<IMatchService, MatchService>();
    services.AddSingleton<ICertificateService, CertificateService>();
    services.AddSingleton<IPackageBuilder, PackageBuilder>();
    services.AddSingleton<AvaloniaDialogService>();
    services.AddSingleton<IDialogService>(provider => provider.GetRequiredService<AvaloniaDialogService>());
    services.AddSingleton<IWizardNavigator, WizardNavigator>();
    services.AddSevenZipSourceOpener();
    services.AddSingleton<WelcomeViewModel>();
    services.AddSingleton<SourcesViewModel>();
    services.AddSingleton<MatchViewModel>();
    services.AddSingleton<CertificateViewModel>();
    services.AddSingleton<BuildViewModel>();
    services.AddSingleton<InstallViewModel>();
    services.AddSingleton<MainWindowViewModel>();
    return services.BuildServiceProvider();
  }
}
