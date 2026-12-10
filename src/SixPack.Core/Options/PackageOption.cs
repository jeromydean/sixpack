using System.Text;
using SixPack.Core.Inventory;

namespace SixPack.Core.Options;

public sealed record OptionReplacement(string RelativePath, string Sha256, long Size);

public sealed record OptionRegistryKey(string HiveFile, string RootKey, string SubKey);

public sealed record OptionTextLine(string RelativePath, string Line);

public sealed record PackageOption(
  string Id,
  string Title,
  string Detail,
  string SwitchLabel,
  IReadOnlyList<string> AddedFiles,
  IReadOnlyList<OptionReplacement> Replacements,
  IReadOnlyList<OptionRegistryKey> RegistryKeys,
  IReadOnlyList<OptionTextLine> TextLines);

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
    [new OptionTextLine("Windows/VBAddin.INI", "VB6IDEMouseWheelAddin.Connect=3")]);

  public static IReadOnlyList<PackageOption> All { get; } = [MouseWheel];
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
