using Microsoft.Extensions.DependencyInjection;
using SixPack.Core.Sources;

namespace SixPack.Sources.SevenZip;

public static class SevenZipSourceServices
{
  public static IServiceCollection AddSevenZipSourceOpener(this IServiceCollection services)
  {
    services.AddSingleton<ISourceOpener, SevenZipSourceOpener>();
    return services;
  }
}
