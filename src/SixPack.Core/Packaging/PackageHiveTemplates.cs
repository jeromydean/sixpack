using System.Reflection;

namespace SixPack.Core.Packaging;

public static class PackageHiveTemplates
{
  public const string RegistryResourceName = "SixPack.Core.Catalog.Registry.dat";

  public const string UserResourceName = "SixPack.Core.Catalog.User.dat";

  public const string UserClassesResourceName = "SixPack.Core.Catalog.UserClasses.dat";

  public static Stream OpenRegistry()
  {
    return Open(RegistryResourceName);
  }

  public static Stream OpenUser()
  {
    return Open(UserResourceName);
  }

  public static Stream OpenUserClasses()
  {
    return Open(UserClassesResourceName);
  }

  private static Stream Open(string name)
  {
    Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
    if (stream is null)
    {
      throw new InvalidOperationException("The package hive template is missing.");
    }

    return stream;
  }
}
