using System.Text;
using SixPack.Core.Inventory;
using SixPack.Core.Options;

namespace SixPack.Core.Matching;

public sealed record PackageNote(string Label, string FileName, string Summary, string Detail);

public static class MissingFileGuide
{
  public static IReadOnlyList<PackageNote> Packages { get; } =
  [
    new PackageNote(
      "SP5",
      "vs6sp5.exe",
      "Full Service Pack 5. FoxPro's updates are in this pack.",
      "Search for vs6sp5.exe or \"Visual Studio 6.0 Service Pack 5\". Microsoft no longer hosts this download, so the file name is the useful search, including on the Internet Archive. This is the full Visual Studio package. Inside it, sp598ent.inf is the Enterprise setup table."),
    new PackageNote(
      "SP6",
      "Vs6sp6.exe",
      "Full Service Pack 6. About 61 MB, with sp698ent.inf inside.",
      "Search for Vs6sp6.exe or \"Visual Studio 6.0 Service Pack 6\". Microsoft no longer hosts this download. vs6sp6vb.exe is the Visual Basic-only package and does not carry the Enterprise files. The full pack contains sp698ent.inf."),
    new PackageNote(
      "KB",
      "VB60SP6-KB3096896-x86-ENU.msi",
      "Common-controls rollup. Still on the Microsoft Download Center.",
      "Search for KB3096896. The Download Center title is \"Microsoft Visual Basic 6.0 Service Pack 6 Security Rollup Update\". The English x86 file is VB60SP6-KB3096896-x86-ENU.msi, about 9.9 MB. The catalog's MSCOMCTL.OCX and COMCTL32.OCX are this rollup. Copies from the discs or Service Pack 6 are older and do not match."),
    new PackageNote(
      "Wheel",
      "VB6MouseWheel.exe",
      "KB 837910. Not on the discs or the service packs.",
      "Article KB 837910, \"Mouse wheel events do not work in the Visual Basic 6.0 IDE\". The download was also called \"VB6 Mouse Wheel.exe\". Microsoft removed it; search VB6MouseWheel.exe, including on the Internet Archive. The file inside that SixPack needs is VB6IDEMouseWheelAddin.dll. A different utility, such as VB6ScrollWheelFix, will not match."),
  ];

  public static string WhereToLook(string relativePath)
  {
    string name = Path.GetFileName(relativePath);
    if (name.Equals("VB6IDEMouseWheelAddin.dll", StringComparison.OrdinalIgnoreCase))
    {
      return "KB 837910, inside VB6MouseWheel.exe (also called \"VB6 Mouse Wheel.exe\"). Microsoft removed this download; search that file name.";
    }

    if (IsProcessorPack(relativePath))
    {
      return "vcpp5.exe, the Visual C++ 6.0 Processor Pack. Add that installer as a source and turn the Processor Pack option on. C2.DLL and MALLOC.H keep their Service Pack 6 bytes when the option is off.";
    }

    if (CreatedFiles.IsCreatedName(relativePath))
    {
      return "SixPack writes this file. It is not on the discs or the service packs.";
    }

    if (name.Equals("CRSWPP.LOG", StringComparison.OrdinalIgnoreCase)
      || name.Equals("ddcerr.log", StringComparison.OrdinalIgnoreCase))
    {
      return "SixPack keeps an empty file here. The captured log is not part of the match.";
    }

    if (relativePath.Contains("/vmodeler/ROSE.INI", StringComparison.OrdinalIgnoreCase))
    {
      return "VSE600ENU1. The catalog hash is that disc file, 6,063 bytes. The layout adds VisibilityAsIcons=Yes.";
    }

    if (relativePath.EndsWith("/VSS/srcsafe.ini", StringComparison.OrdinalIgnoreCase))
    {
      return "VSE600ENU2 and VSE600ENU1 carry the same srcsafe.ini, 1,068 bytes. The catalog hash is that file. The layout adds Img_File and Img_Folder.";
    }

    if (name.Equals("MSVBVM60.DLL", StringComparison.OrdinalIgnoreCase))
    {
      return "Windows already includes this runtime as C:\\Windows\\SysWOW64\\MSVBVM60.DLL, version 6.00.9848. SixPack counts that copy when the SHA-256 matches. Service Pack 6 ships older build 6.0.97.82, which does not match.";
    }

    if (InstalledWindowsFiles.IsControlBackup(relativePath))
    {
      return "SixPack uses the 32-bit file already in C:\\Windows\\SysWOW64. The catalog hash is the Windows 10 21H2 copy, and a newer Windows build has different bytes. The SysWOW64 file counts either way. System32 on 64-bit Windows is the 64-bit build and is left alone.";
    }

    if (relativePath.StartsWith("SystemX86/", StringComparison.OrdinalIgnoreCase)
      && (name.Equals("mscomctl.ocx", StringComparison.OrdinalIgnoreCase) || name.Equals("comctl32.ocx", StringComparison.OrdinalIgnoreCase)))
    {
      return "KB3096896, file VB60SP6-KB3096896-x86-ENU.msi. Still listed on the Microsoft Download Center as the Visual Basic 6.0 Service Pack 6 Security Rollup Update.";
    }

    return "Visual Studio 6 Enterprise discs, or vs6sp5.exe / Vs6sp6.exe if a service pack replaced this file. An older copy of the same name does not match.";
  }

  public static string Export(IReadOnlyList<InventoryEntry> missing)
  {
    StringBuilder text = new();
    text.AppendLine("SixPack");
    text.AppendLine("Files still missing");
    text.AppendLine($"{missing.Count:N0} required file{(missing.Count == 1 ? "" : "s")}");
    text.AppendLine();
    text.AppendLine("SixPack does not download these files. You already need to own them.");
    text.AppendLine("A match is the SHA-256 of the file. The same name with older contents still counts as missing.");
    text.AppendLine();
    text.AppendLine("Where to look");
    foreach (PackageNote package in Packages)
    {
      text.AppendLine();
      text.AppendLine($"{package.Label}  {package.FileName}");
      text.AppendLine(package.Detail);
    }

    text.AppendLine();
    text.AppendLine("Everything else");
    text.AppendLine("Visual Studio 6 Enterprise discs. Service Pack 5 (vs6sp5.exe) and Service Pack 6 (Vs6sp6.exe) replace some of those files with newer bytes.");
    text.AppendLine();
    text.AppendLine("Missing files");
    foreach (InventoryEntry entry in missing.OrderBy(Rank).ThenBy(entry => entry.RelativePath, StringComparer.OrdinalIgnoreCase))
    {
      text.AppendLine();
      text.AppendLine(entry.RelativePath);
      text.AppendLine($"  {entry.Size:N0} bytes");
      text.AppendLine($"  sha256 {entry.Sha256}");
      text.AppendLine($"  {WhereToLook(entry.RelativePath)}");
    }

    text.AppendLine();
    return text.ToString();
  }

  private static bool IsProcessorPack(string relativePath)
  {
    foreach (string path in PackageOptions.ProcessorPack.AddedFiles)
    {
      if (path.Equals(relativePath, StringComparison.OrdinalIgnoreCase))
      {
        return true;
      }
    }

    foreach (OptionReplacement replacement in PackageOptions.ProcessorPack.Replacements)
    {
      if (replacement.RelativePath.Equals(relativePath, StringComparison.OrdinalIgnoreCase))
      {
        return true;
      }
    }

    return false;
  }

  private static int Rank(InventoryEntry entry)
  {
    string name = Path.GetFileName(entry.RelativePath);
    if (name.Equals("VB6IDEMouseWheelAddin.dll", StringComparison.OrdinalIgnoreCase))
    {
      return 0;
    }

    if (entry.RelativePath.StartsWith("SystemX86/", StringComparison.OrdinalIgnoreCase)
      && (name.Equals("mscomctl.ocx", StringComparison.OrdinalIgnoreCase) || name.Equals("comctl32.ocx", StringComparison.OrdinalIgnoreCase)))
    {
      return 1;
    }

    return 2;
  }
}
