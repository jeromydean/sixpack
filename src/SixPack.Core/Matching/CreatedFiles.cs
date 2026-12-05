using System.Text;
using SixPack.Core.Inventory;

namespace SixPack.Core.Matching;

public static class CreatedFiles
{
  public sealed record CreatedFile(string Name, string Sha256, long Size, string Text, byte[] Content);

  private static readonly CreatedFile[] Known =
  [
    File(
      "mdm.ini",
      "d973a2a37cd43ab6aa44e28497ba2606723fee2984c44e5de78fa5f84420b952",
      126,
      """
      [{F200A7E7-DEA5-11D0-B854-00A0244A1DE2}]
      Dynamic Debugging=3
      [{F200A7E6-DEA5-11D0-B854-00A0244A1DE2}]
      Dynamic Debugging=3
      """),
    File(
      "ODBC.INI",
      "fddec7e5dbad0be5241e8614e00bd980e4ef7e48d29b70d275e80aa012e584cb",
      288,
      """
      [ODBC 32 bit Data Sources]
      Visual FoxPro Tables=Microsoft Visual FoxPro Driver (32 bit)
      Visual FoxPro Database=Microsoft Visual FoxPro Driver (32 bit)
      [Visual FoxPro Tables]
      Driver32=C:\Windows\system32\vfpodbc.dll
      [Visual FoxPro Database]
      Driver32=C:\Windows\system32\vfpodbc.dll
      """),
    File(
      "ODBCINST.INI",
      "66ac65b7ce2d840a0af5e318b16e63ddfd9d2536ebb02622cc73566d63c3b2ac",
      1470,
      """
      [Microsoft Text Driver (*.txt; *.csv) (32 bit)]
      Driver=C:\Windows\system32\odbcjt32.dll
      Setup=C:\Windows\system32\odtext32.dll
      32Bit=1
      [ODBC 32 bit Drivers]
      Microsoft Text Driver (*.txt; *.csv) (32 bit)=Installed
      Microsoft Paradox Driver (*.db ) (32 bit)=Installed
      Microsoft Visual FoxPro Driver (32 bit)=Installed
      Microsoft FoxPro Driver (*.dbf) (32 bit)=Installed
      Microsoft Excel Driver (*.xls) (32 bit)=Installed
      Microsoft dBase Driver (*.dbf) (32 bit)=Installed
      Microsoft Access Driver (*.mdb) (32 bit)=Installed
      SQL Server (32 bit)=Installed
      [Microsoft Paradox Driver (*.db ) (32 bit)]
      Driver=C:\Windows\system32\odbcjt32.dll
      Setup=C:\Windows\system32\odpdx32.dll
      32Bit=1
      [Microsoft Visual FoxPro Driver (32 bit)]
      Driver=C:\Windows\system32\vfpodbc.dll
      Setup=C:\Windows\system32\vfpodbc.dll
      32Bit=1
      [Microsoft FoxPro Driver (*.dbf) (32 bit)]
      Driver=C:\Windows\system32\odbcjt32.dll
      Setup=C:\Windows\system32\odfox32.dll
      32Bit=1
      [Microsoft Excel Driver (*.xls) (32 bit)]
      Driver=C:\Windows\system32\odbcjt32.dll
      Setup=C:\Windows\system32\odexl32.dll
      32Bit=1
      [Microsoft dBase Driver (*.dbf) (32 bit)]
      Driver=C:\Windows\system32\odbcjt32.dll
      Setup=C:\Windows\system32\oddbse32.dll
      32Bit=1
      [Microsoft Access Driver (*.mdb) (32 bit)]
      Driver=C:\Windows\system32\odbcjt32.dll
      Setup=C:\Windows\system32\odbcjt32.dll
      32Bit=1
      [SQL Server (32 bit)]
      Driver=C:\Windows\system32\sqlsrv32.dll
      Setup=C:\Windows\system32\sqlsrv32.dll
      32Bit=1
      """),
    File(
      "VB.INI",
      "f2e12279f88ee19c596734d5f1d8a750b74924ea19dbae4111826a16208a5ce7",
      1273,
      """
      [VBX Conversions32]
      msmapi.vbx={20C62CAE-15DA-101B-B9A8-444553540000}#1.1#0;C:\Windows\system32\msmapi32.ocx
      mci.vbx={C1A8AF28-1257-101B-8FB0-0020AF039CA3}#1.0#0;C:\Windows\system32\mci32.ocx
      mscomm.vbx={648A5603-2C6E-101B-82B6-000000000014}#1.0#0;C:\Windows\system32\mscomm32.ocx
      msmasked.vbx={C932BA88-4374-101B-A56C-00AA003668DC}#1.0#0;C:\Windows\system32\msmask32.ocx
      picclip.vbx={27395F88-0C0C-101B-A3C9-08002B2F49FB}#1.0#0;C:\Windows\system32\picclp32.ocx
      cmdialog.vbx={F9043C88-F6F2-101A-A3C9-08002B2F49FB}#1.0#0;C:\Windows\system32\comdlg32.ocx
      msoutlin.vbx={BE4F3AC8-AEC9-101A-947B-00DD010F7B46}#1.0#0;C:\Windows\system32\msoutl32.ocx
      anibuton.vbx={F72CC888-5ADC-101B-A56C-00AA003668DC}#1.0#0;C:\Windows\system32\anibtn32.ocx
      graph.vbx={0842D103-1E19-101B-9AAF-1A1626551E7C}#1.0#0;C:\Windows\system32\graph32.ocx
      gauge.vbx={7A080CC8-26E2-101B-AEBD-04021C009402}#1.0#0;C:\Windows\system32\gauge32.ocx
      keystat.vbx={B9D22273-0C24-101B-AEBD-04021C009402}#1.0#0;C:\Windows\system32\keysta32.ocx
      spin.vbx={B16553C3-06DB-101B-85B2-0000C009BE81}#1.0#0;C:\Windows\system32\spin32.ocx
      threed.vbx={0BA686C6-F7D3-101A-993E-0000C0EF6F5E}#1.0#0;C:\Windows\system32\threed32.ocx
      grid.vbx={A8B3B723-0B5A-101B-B22E-00AA0037B2FC}#1.0#0;C:\Windows\system32\grid32.ocx
      """),
    File(
      "VBAddin.INI",
      "2c4d853943e15e28c179582e0465f8752e01fb85aaa08618ca84573be94465c2",
      126,
      """
      [Add-Ins32]
      RVBAddInMenus.Connector=0
      RVBAddIn.Connector=0
      vbscc=1
      DTCFrameWork.AddIn=0
      VB6IDEMouseWheelAddin.Connect=3
      """),
    File(
      "VCVARS32.BAT",
      "0b7fbb14f0a9ad3340242b7f8c0affe52b52c6bc10190a76c1385184f3e786ce",
      1067,
      """
      @echo off
      rem
      rem Root of Visual Developer Studio Common files.
      set VSCommonDir=C:\Program Files (x86)\Microsoft Visual Studio\Common

      rem
      rem Root of Visual Developer Studio installed files.
      rem
      set MSDevDir=C:\Program Files (x86)\Microsoft Visual Studio\Common\msdev98

      rem
      rem Root of Visual C++ installed files.
      rem
      set MSVCDir=C:\Program Files (x86)\Microsoft Visual Studio\VC98

      rem
      rem VcOsDir is used to help create either a Windows 95 or Windows NT specific path.
      rem
      set VcOsDir=WIN95
      if "%OS%" == "Windows_NT" set VcOsDir=WINNT

      rem
      echo Setting environment for using Microsoft Visual C++ tools.
      rem

      if "%OS%" == "Windows_NT" set PATH=%MSDevDir%\BIN;%MSVCDir%\BIN;%VSCommonDir%\TOOLS\%VcOsDir%;%VSCommonDir%\TOOLS;%PATH%
      if "%OS%" == "" set PATH="%MSDevDir%\BIN";"%MSVCDir%\BIN";"%VSCommonDir%\TOOLS\%VcOsDir%";"%VSCommonDir%\TOOLS";"%windir%\SYSTEM";"%PATH%"
      set INCLUDE=%MSVCDir%\ATL\INCLUDE;%MSVCDir%\INCLUDE;%MSVCDir%\MFC\INCLUDE;%INCLUDE%
      set LIB=%MSVCDir%\LIB;%MSVCDir%\MFC\LIB;%LIB%

      set VcOsDir=
      set VSCommonDir=


      """),
    File(
      "Vs6Cmd.cmd",
      "3a8008490a4d572f2b47306a8cf660363106d59caf89d3aa8eeecc46ab5f9f5e",
      341,
      """
      @echo off
      rem Call this script so PATH, INCLUDE, and LIB point at the Visual C++ 6 tools in this package.
      set "VC98=%~dp0.."
      set "VS=%VC98%\.."
      set "PATH=%VC98%\BIN;%VS%\Common\MSDev98\Bin;%VS%\Common\Tools;%PATH%"
      set "INCLUDE=%VC98%\INCLUDE;%VC98%\MFC\INCLUDE;%VC98%\ATL\INCLUDE;%INCLUDE%"
      set "LIB=%VC98%\LIB;%VC98%\MFC\LIB;%LIB%"
      """),
    Binary(
      "Visual SourceSafe Readme.lnk",
      "3409def228df823997ca791ae84be9affbc2b8caf3468ca8c77a82c8abd10038",
      236,
      ReadmeShortcut.Create()),
  ];

  public static IReadOnlyList<CreatedFile> Files => Known;

  public static bool CanCreate(InventoryEntry entry)
  {
    foreach (CreatedFile file in Known)
    {
      if (file.Size == entry.Size && file.Sha256.Equals(entry.Sha256, StringComparison.OrdinalIgnoreCase))
      {
        return true;
      }
    }

    return false;
  }

  public static bool IsCreatedHash(string hash)
  {
    foreach (CreatedFile file in Known)
    {
      if (file.Sha256.Equals(hash, StringComparison.OrdinalIgnoreCase))
      {
        return true;
      }
    }

    return false;
  }

  public static bool IsCreatedName(string relativePath)
  {
    string name = Path.GetFileName(relativePath);
    foreach (CreatedFile file in Known)
    {
      if (file.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
      {
        return true;
      }
    }

    return false;
  }

  private static CreatedFile File(string name, string sha256, long size, string text)
  {
    string newlines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);
    if (newlines.EndsWith("\r\n", StringComparison.Ordinal) == false)
    {
      newlines += "\r\n";
    }

    return new CreatedFile(name, sha256, size, newlines, Encoding.ASCII.GetBytes(newlines));
  }

  private static CreatedFile Binary(string name, string sha256, long size, byte[] content)
  {
    return new CreatedFile(name, sha256, size, "", content);
  }
}
