using System.Reflection;

namespace SixPack.Core.Packaging;

public static class AppInstallerUx
{
  public const string ResourceName = "SixPack.Core.Catalog.MSIXAppInstallerData.xml";
  public const string DirectoryName = "MSIX.AppInstaller.Data";
  public const string FileName = "MSIXAppInstallerData.xml";
  public const string LogoFileName = "AppInstaller96x96.png";

  public static Stream Open()
  {
    Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
    if (stream is null)
    {
      throw new InvalidOperationException("The App Installer branding file is missing.");
    }

    return stream;
  }

  public static void Write(string layout)
  {
    string directory = Path.Combine(layout, DirectoryName);
    Directory.CreateDirectory(directory);
    string destination = Path.Combine(directory, FileName);
    using Stream stream = Open();
    using FileStream output = File.Create(destination);
    stream.CopyTo(output);
  }
}
