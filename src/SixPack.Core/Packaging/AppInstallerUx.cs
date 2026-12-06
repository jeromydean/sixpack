using System.Reflection;

namespace SixPack.Core.Packaging;

public static class AppInstallerUx
{
  public const string ResourceName = "SixPack.Core.Catalog.MSIXAppInstallerData.xml";
  public const string DirectoryName = "MSIX.AppInstaller.Data";
  public const string FileName = "MSIXAppInstallerData.xml";
  public const string LogoResourceName = "SixPack.Core.Assets.square_logo.png";
  public const string LogoFileName = "AppInstallerLogo.png";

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
    using (Stream stream = Open())
    {
      using FileStream output = File.Create(destination);
      stream.CopyTo(output);
    }

    string assets = Path.Combine(layout, "Assets");
    Directory.CreateDirectory(assets);
    using Stream logo = OpenLogo();
    using FileStream logoOutput = File.Create(Path.Combine(assets, LogoFileName));
    logo.CopyTo(logoOutput);
  }

  public static Stream OpenLogo()
  {
    Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(LogoResourceName);
    if (stream is null)
    {
      throw new InvalidOperationException("The App Installer logo is missing.");
    }

    return stream;
  }
}
