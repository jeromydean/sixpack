namespace SixPack.Core.Packaging;

public static class SdkPackagingTools
{
  public const string PackageId = "Microsoft.Windows.SDK.BuildTools";

  public const string PackageVersion = "10.0.28000.3231";

  public static readonly string[] FileNames =
  [
    "makeappx.exe",
    "signtool.exe",
    "signtool.exe.manifest",
    "appxpackaging.dll",
    "appxsip.dll",
    "ComparePackage.exe",
    "makepri.exe",
    "Microsoft.ComparePackage.Lib.dll",
    "Microsoft.PackageEditor.Lib.dll",
    "Microsoft.Windows.Build.Appx.AppxPackaging.dll.manifest",
    "Microsoft.Windows.Build.Appx.AppxSip.dll.manifest",
    "Microsoft.Windows.Build.Appx.OpcServices.dll.manifest",
    "Microsoft.Windows.Build.Signing.mssign32.dll.manifest",
    "Microsoft.Windows.Build.Signing.wintrust.dll.manifest",
    "msisip.dll",
    "mssign32.dll",
    "opcservices.dll",
    "PackageEditor.exe",
    "wintrust.dll",
    "wintrust.dll.ini",
    "en-US/AppxPackaging.dll.mui",
    "NOTICE.txt",
  ];

  public static string Directory(string? baseDirectory = null)
  {
    string root = baseDirectory ?? AppContext.BaseDirectory;
    return Path.Combine(root, "tools", "windows-sdk");
  }

  public static string MakeAppx(string? baseDirectory = null)
  {
    return Path.Combine(Directory(baseDirectory), "makeappx.exe");
  }

  public static string SignTool(string? baseDirectory = null)
  {
    return Path.Combine(Directory(baseDirectory), "signtool.exe");
  }
}
