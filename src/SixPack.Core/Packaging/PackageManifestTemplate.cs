using System.Reflection;

namespace SixPack.Core.Packaging;

public static class PackageManifestTemplate
{
  public const string ResourceName = "SixPack.Core.Catalog.AppxManifest.xml";

  public static Stream Open()
  {
    Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
    if (stream is null)
    {
      throw new InvalidOperationException("The package manifest template is missing.");
    }

    return stream;
  }
}
