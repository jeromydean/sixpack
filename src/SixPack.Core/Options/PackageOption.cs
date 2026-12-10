using System.Text;
using SixPack.Core.Inventory;

namespace SixPack.Core.Options;

public sealed record OptionReplacement(string RelativePath, string Sha256, long Size);

public sealed record OptionRegistryKey(string HiveFile, string RootKey, string SubKey);

public sealed record OptionTextLine(string RelativePath, string Line);

public sealed record OptionRegistryValue(string HiveFile, string Key, string Name, uint Type, byte[] Data);

public sealed record PackageOption(
  string Id,
  string Title,
  string Detail,
  string SwitchLabel,
  IReadOnlyList<string> AddedFiles,
  IReadOnlyList<OptionReplacement> Replacements,
  IReadOnlyList<OptionRegistryKey> RegistryKeys,
  IReadOnlyList<OptionTextLine> TextLines,
  IReadOnlyList<OptionRegistryValue> RegistryValues);

public static class PackageOptions
{
  public const string MouseWheelId = "mouse-wheel";

  private const string ClassesRoot = @"REGISTRY\MACHINE\SOFTWARE\Classes";

  public static PackageOption MouseWheel { get; } = new(
    MouseWheelId,
    "Mouse wheel",
    "Visual Basic 6 does not scroll with the mouse wheel. Microsoft's add-in from KB 837910 does. SixPack registers VB6IDEMouseWheelAddin.dll and loads it when Visual Basic starts. Leave this off unless you have that DLL.",
    "Include the mouse-wheel add-in",
    ["ProgramFilesX86/Microsoft Visual Studio/VB98/VB6IDEMouseWheelAddin.dll"],
    [],
    [
      new OptionRegistryKey("Registry.dat", ClassesRoot, @"VB6IDEMouseWheelAddin.Connect"),
      new OptionRegistryKey("Registry.dat", ClassesRoot, @"WOW6432Node\CLSID\{C3A92F28-6ABC-444C-BFCB-07DE046E7B5E}"),
      new OptionRegistryKey("Registry.dat", ClassesRoot, @"TypeLib\{1B45A1FF-B7A8-4D8D-9221-427693E491B2}"),
      new OptionRegistryKey("Registry.dat", ClassesRoot, @"Interface\{3AB8D407-9177-4E4D-B49F-F59B69E2FF54}"),
      new OptionRegistryKey("Registry.dat", ClassesRoot, @"WOW6432Node\Interface\{3AB8D407-9177-4E4D-B49F-F59B69E2FF54}"),
    ],
    [new OptionTextLine("Windows/VBAddin.INI", "VB6IDEMouseWheelAddin.Connect=3")],
    []);

  public const string ProcessorPackId = "processor-pack";

  private const string ServicePacksKey = @"REGISTRY\MACHINE\SOFTWARE\WOW6432Node\Microsoft\VisualStudio\6.0\ServicePacks";

  public static PackageOption ProcessorPack { get; } = new(
    ProcessorPackId,
    "Processor Pack",
    "The Visual C++ 6.0 Processor Pack adds the MMX, SSE, and 3DNow! headers, the samples, and its own C2.DLL. The files come from vcpp5.exe. Leave this off unless you have that installer.",
    "Include the Processor Pack",
    ProcessorPackFileList(),
    ProcessorPackReplacementList(),
    [],
    [],
    [new OptionRegistryValue("Registry.dat", ServicePacksKey, "ProcessorPack", 1, [])]);

  public static IReadOnlyList<PackageOption> All { get; } = [MouseWheel, ProcessorPack];

  private static string[] ProcessorPackFileList()
  {
    return
  [
    "ProgramFilesX86/Microsoft Visual Studio/Common/MSDev98/Bin/DISABLESIMD.REG",
    "ProgramFilesX86/Microsoft Visual Studio/Common/MSDev98/Bin/ENABLESIMD.REG",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Bin/H2INC.ERR",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Bin/H2INC.EXE",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Bin/ML.ERR",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Bin/ML.EXE",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/CRT/SRC/ALIGN.C",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Include/DVEC.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Include/EMMINTRIN.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Include/FVEC.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Include/IVEC.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Include/MM3DNOW.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Include/MMINTRIN.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Include/XMMINTRIN.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/MASMREF.DOC",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/PPREADME.HTM",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/PROCPACK.CHM",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/ADETECT.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/ADSP.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/AMATH.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/AMATRIX.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/AMD3DX.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/AMDLIB.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/AQUAT.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/ATRANS.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/AVECTOR.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/DETECT.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/DSP_LIB.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/IDSP.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/IMATH.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/IMATRX.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/IQUAT.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/ITRANS.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/IVECT.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/MATH_LIB.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/MATRX_LIB.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/QUAT_LIB.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/TESTLIB.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/TRANS_LIB.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Asdk/VECT_LIB.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/ADETECT.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/ADSP.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/AMATH.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/AMATRIX.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/AQUAT.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/ATRANS.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/AVECTOR.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/DETECT.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/DSP_LIB.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/IDSP.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/IMATH.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/IMATRX.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/INTRINSICS.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/IQUAT.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/ITRANS.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/IVECT.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/MATH_LIB.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/MATRX_LIB.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/QUAT_LIB.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/TESTLIB.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/TRANS_LIB.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/Amd/Isdk/VECT_LIB.CPP",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/CPUID/CPUID.C",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/CPUID/CPUID.H",
    "ProgramFilesX86/Microsoft Visual Studio/VC98/Samples/CPUID/MAIN.C",
  ];
  }

  private static OptionReplacement[] ProcessorPackReplacementList()
  {
    return
    [
      new("ProgramFilesX86/Microsoft Visual Studio/VC98/Bin/C2.DLL", "6c8e3988a5ccd69a9f9829b5c7512848d71c018b8d24be3928d7b00b5f79f231", 856113),
      new("ProgramFilesX86/Microsoft Visual Studio/VC98/Include/MALLOC.H", "57ce000cb8f16cd4eefe76c2a1e92f6ecb139949b5e200c769e138954d4139c0", 4167),
    ];
  }
}

public sealed class PackageOptionSelection
{
  private readonly IReadOnlyList<PackageOption> _options;
  private readonly HashSet<string> _enabled;

  private PackageOptionSelection(IReadOnlyList<PackageOption> options, IReadOnlyCollection<string>? enabled)
  {
    _options = options;
    _enabled = new HashSet<string>(enabled ?? [], StringComparer.OrdinalIgnoreCase);
  }

  public static PackageOptionSelection For(IReadOnlyCollection<string>? enabled)
  {
    return new PackageOptionSelection(PackageOptions.All, enabled);
  }

  internal static PackageOptionSelection For(IReadOnlyList<PackageOption> options, IReadOnlyCollection<string>? enabled)
  {
    return new PackageOptionSelection(options, enabled);
  }

  public bool Omits(string relativePath)
  {
    bool listed = false;
    foreach (PackageOption option in _options)
    {
      foreach (string path in option.AddedFiles)
      {
        if (!path.Equals(relativePath, StringComparison.OrdinalIgnoreCase))
        {
          continue;
        }

        listed = true;
        if (_enabled.Contains(option.Id))
        {
          return false;
        }
      }
    }

    return listed;
  }

  public InventoryEntry Apply(InventoryEntry entry)
  {
    foreach (PackageOption option in _options)
    {
      if (!_enabled.Contains(option.Id))
      {
        continue;
      }

      foreach (OptionReplacement replacement in option.Replacements)
      {
        if (replacement.RelativePath.Equals(entry.RelativePath, StringComparison.OrdinalIgnoreCase))
        {
          return entry with { Sha256 = replacement.Sha256, Size = replacement.Size };
        }
      }
    }

    if (IsSelectedAddition(entry.RelativePath))
    {
      return entry with { Required = true };
    }

    return entry;
  }

  public IReadOnlyList<OptionRegistryKey> KeysToRemove
  {
    get
    {
      List<OptionRegistryKey> keys = [];
      foreach (PackageOption option in _options)
      {
        if (_enabled.Contains(option.Id))
        {
          continue;
        }

        keys.AddRange(option.RegistryKeys);
      }

      return keys;
    }
  }

  public IReadOnlyList<OptionRegistryValue> ValuesToSet
  {
    get
    {
      List<OptionRegistryValue> values = [];
      foreach (PackageOption option in _options)
      {
        if (!_enabled.Contains(option.Id))
        {
          continue;
        }

        values.AddRange(option.RegistryValues);
      }

      return values;
    }
  }

  public byte[] AdjustText(string relativePath, byte[] content)
  {
    string text = Encoding.ASCII.GetString(content);
    string current = text;
    foreach (PackageOption option in _options)
    {
      if (_enabled.Contains(option.Id))
      {
        continue;
      }

      foreach (OptionTextLine line in option.TextLines)
      {
        if (!line.RelativePath.Equals(relativePath, StringComparison.OrdinalIgnoreCase))
        {
          continue;
        }

        current = StripLine(current, line.Line);
      }
    }

    if (ReferenceEquals(current, text))
    {
      return content;
    }

    return Encoding.ASCII.GetBytes(current);
  }

  private bool IsSelectedAddition(string relativePath)
  {
    foreach (PackageOption option in _options)
    {
      if (!_enabled.Contains(option.Id))
      {
        continue;
      }

      foreach (string path in option.AddedFiles)
      {
        if (path.Equals(relativePath, StringComparison.OrdinalIgnoreCase))
        {
          return true;
        }
      }
    }

    return false;
  }

  private static string StripLine(string text, string line)
  {
    string removed = text.Replace(line + "\r\n", "", StringComparison.Ordinal);
    if (!ReferenceEquals(removed, text))
    {
      return removed;
    }

    return text.Replace(line + "\n", "", StringComparison.Ordinal);
  }
}
