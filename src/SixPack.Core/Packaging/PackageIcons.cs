using System.Text;
using System.Text.Json;
using System.Xml;

namespace SixPack.Core.Packaging;

internal static class PackageIcons
{
  internal readonly record struct Result(int FromPrograms, int KeptLogo);

  public static Result Replace(string layout, string manifestPath, string? psfDirectory)
  {
    int fromPrograms = 0;
    int keptLogo = 0;
    XmlDocument manifest = new();
    manifest.Load(manifestPath);
    Dictionary<string, string> launchers = ReadLaunchers(psfDirectory);
    Dictionary<string, ShortcutIcon> shortcuts = ReadShortcuts(layout);
    Dictionary<string, HiveFileIcons.RegisteredIcon> fileIcons = HiveFileIcons.Read(Path.Combine(layout, "Registry.dat"));
    Dictionary<string, IReadOnlyList<PeIcons.Group>> cache = new(StringComparer.OrdinalIgnoreCase);
    HashSet<string> written = new(StringComparer.OrdinalIgnoreCase);
    string assetDirectory = Path.Combine(layout, "Assets");
    Directory.CreateDirectory(assetDirectory);

    XmlNodeList? applications = manifest.SelectNodes("//*[local-name()='Application']");
    if (applications is null)
    {
      return new Result(0, 0);
    }

    foreach (XmlNode node in applications)
    {
      if (node is not XmlElement application)
      {
        continue;
      }

      string id = application.GetAttribute("Id");
      string executable = application.GetAttribute("Executable");
      if (executable.Equals("PsfLauncher32.exe", StringComparison.OrdinalIgnoreCase)
        && launchers.TryGetValue(id, out string? launched))
      {
        executable = launched;
      }

      IReadOnlyList<PeIcons.Group> program = Groups(layout, executable, cache);
      int iconIndex = 0;
      bool iconIsResource = false;
      if (program.Count == 0)
      {
        BorrowShortcutIcon(layout, shortcuts, DisplayName(application), cache, ref program, ref iconIndex, ref iconIsResource);
      }

      if (program.Count == 0)
      {
        BorrowAnalyzeIcon(layout, executable, cache, ref program, ref iconIndex, ref iconIsResource);
      }

      foreach (string logo in LogoAttributes(application))
      {
        if (!written.Add(Path.GetFileName(logo)))
        {
          continue;
        }

        if (TryWrite(assetDirectory, logo, program, iconIndex, iconIsResource))
        {
          fromPrograms++;
        }
        else
        {
          keptLogo++;
        }
      }

      XmlNodeList? associations = application.SelectNodes(".//*[local-name()='FileTypeAssociation']");
      if (associations is null)
      {
        continue;
      }

      foreach (XmlNode association in associations)
      {
        string? logo = ChildText(association, "Logo");
        if (string.IsNullOrWhiteSpace(logo) || !written.Add(Path.GetFileName(logo)))
        {
          continue;
        }

        IReadOnlyList<PeIcons.Group> source = program;
        int selector = 0;
        bool resourceId = false;
        string? extension = ChildText(association, "FileType");
        if (!string.IsNullOrWhiteSpace(extension))
        {
          string key = extension.Trim().TrimStart('.');
          if (fileIcons.TryGetValue(key, out HiveFileIcons.RegisteredIcon registered))
          {
            IReadOnlyList<PeIcons.Group> registeredGroups = Groups(layout, registered.LayoutRelativePath, cache);
            if (registeredGroups.Count > 0)
            {
              source = registeredGroups;
              selector = registered.Selector;
              resourceId = registered.ResourceId;
            }
          }
        }

        if (TryWrite(assetDirectory, logo, source, selector, resourceId) || TryWrite(assetDirectory, logo, program, 0, false))
        {
          fromPrograms++;
        }
        else
        {
          keptLogo++;
        }
      }
    }

    return new Result(fromPrograms, keptLogo);
  }

  private static bool TryWrite(string assetDirectory, string logo, IReadOnlyList<PeIcons.Group> groups, int index, bool resourceId)
  {
    PeIcons.Group? group = Find(groups, index, resourceId);
    if (group is null || group.Images.Count == 0)
    {
      return false;
    }

    string fileName = Path.GetFileName(logo);
    (int width, int height) = LogoTiles.CanvasSize(fileName);
    bool center = width >= 310 || height >= 310;
    bool largest = center || width >= 150 || height >= 150;
    LogoTiles.RgbaImage chosen = largest
      ? group.Images.OrderByDescending(image => image.Width * image.Height).First()
      : group.Images.OrderBy(image => Math.Abs(image.Width - width) + Math.Abs(image.Height - height)).First();
    LogoTiles.RgbaImage placed = center ? Fit(chosen, width, height) : chosen.Scale(width, height);
    File.WriteAllBytes(Path.Combine(assetDirectory, fileName), LogoTiles.EncodePng(placed));
    return true;
  }

  private static LogoTiles.RgbaImage Fit(LogoTiles.RgbaImage image, int width, int height)
  {
    if (image.Width > width || image.Height > height)
    {
      double scale = Math.Min(width / (double)image.Width, height / (double)image.Height);
      int fittedWidth = Math.Max(1, (int)Math.Round(image.Width * scale));
      int fittedHeight = Math.Max(1, (int)Math.Round(image.Height * scale));
      image = image.Scale(fittedWidth, fittedHeight);
    }

    return image.Center(width, height);
  }

  private static PeIcons.Group? Find(IReadOnlyList<PeIcons.Group> groups, int selector, bool resourceId)
  {
    if (groups.Count == 0)
    {
      return null;
    }

    if (resourceId)
    {
      foreach (PeIcons.Group group in groups)
      {
        if (group.Id == selector)
        {
          return group;
        }
      }

      return null;
    }

    if (selector >= 0 && selector < groups.Count)
    {
      return groups[selector];
    }

    return null;
  }

  private static IReadOnlyList<PeIcons.Group> Groups(string layout, string relative, Dictionary<string, IReadOnlyList<PeIcons.Group>> cache)
  {
    if (string.IsNullOrWhiteSpace(relative))
    {
      return [];
    }

    string full = Path.Combine(layout, relative.Replace('/', '\\'));
    if (cache.TryGetValue(full, out IReadOnlyList<PeIcons.Group>? groups))
    {
      return groups;
    }

    groups = File.Exists(full) ? PeIcons.Read(full) : [];
    cache.Add(full, groups);
    return groups;
  }

  private readonly record struct ShortcutIcon(string Path, int Index);

  private static void BorrowShortcutIcon(
    string layout,
    Dictionary<string, ShortcutIcon> shortcuts,
    string displayName,
    Dictionary<string, IReadOnlyList<PeIcons.Group>> cache,
    ref IReadOnlyList<PeIcons.Group> program,
    ref int iconIndex,
    ref bool iconIsResource)
  {
    if (displayName.Length == 0 || !shortcuts.TryGetValue(displayName, out ShortcutIcon shortcut))
    {
      return;
    }

    string? relative = LayoutFile(layout, shortcut.Path);
    if (relative is null)
    {
      return;
    }

    IReadOnlyList<PeIcons.Group> borrowed = Groups(layout, relative, cache);
    if (borrowed.Count == 0)
    {
      return;
    }

    program = borrowed;
    iconIsResource = shortcut.Index < 0;
    iconIndex = Math.Abs(shortcut.Index);
  }

  private static void BorrowAnalyzeIcon(
    string layout,
    string executable,
    Dictionary<string, IReadOnlyList<PeIcons.Group>> cache,
    ref IReadOnlyList<PeIcons.Group> program,
    ref int iconIndex,
    ref bool iconIsResource)
  {
    string normalized = executable.Replace('/', '\\');
    if (!normalized.EndsWith("\\ANALYZE.exe", StringComparison.OrdinalIgnoreCase))
    {
      return;
    }

    string? directory = Path.GetDirectoryName(normalized);
    if (string.IsNullOrEmpty(directory))
    {
      return;
    }

    IReadOnlyList<PeIcons.Group> borrowed = Groups(layout, Path.Combine(directory, "SSADMIN.exe"), cache);
    if (borrowed.Count < 2)
    {
      return;
    }

    program = borrowed;
    iconIndex = 1;
    iconIsResource = false;
  }

  private static string DisplayName(XmlElement application)
  {
    if (application.SelectSingleNode(".//*[local-name()='VisualElements']") is not XmlElement visual)
    {
      return "";
    }

    return visual.GetAttribute("DisplayName").Trim();
  }

  private static Dictionary<string, ShortcutIcon> ReadShortcuts(string layout)
  {
    Dictionary<string, ShortcutIcon> shortcuts = new(StringComparer.OrdinalIgnoreCase);
    if (!Directory.Exists(layout))
    {
      return shortcuts;
    }

    IEnumerable<string> files;
    try
    {
      files = Directory.EnumerateFiles(layout, "*.lnk", SearchOption.AllDirectories);
    }
    catch (IOException)
    {
      return shortcuts;
    }
    catch (UnauthorizedAccessException)
    {
      return shortcuts;
    }

    foreach (string file in files)
    {
      if (!TryReadShortcut(file, out string iconPath, out int index))
      {
        continue;
      }

      shortcuts[Path.GetFileNameWithoutExtension(file)] = new ShortcutIcon(iconPath, index);
    }

    return shortcuts;
  }

  private static bool TryReadShortcut(string path, out string iconPath, out int index)
  {
    iconPath = "";
    index = 0;
    try
    {
      byte[] file = File.ReadAllBytes(path);
      if (file.Length < 0x4C)
      {
        return false;
      }

      int header = ReadU32(file, 0);
      if (header < 0x4C || header > file.Length)
      {
        return false;
      }

      int flags = ReadU32(file, 0x14);
      if ((flags & 0x40) == 0)
      {
        return false;
      }

      index = ReadU32(file, 0x38);
      int position = header;
      if ((flags & 0x1) != 0)
      {
        if (position > file.Length - 2)
        {
          return false;
        }

        int size = ReadU16(file, position);
        if (position > file.Length - 2 - size)
        {
          return false;
        }

        position += 2 + size;
      }

      if ((flags & 0x2) != 0)
      {
        if (position > file.Length - 4)
        {
          return false;
        }

        int size = ReadU32(file, position);
        if (size < 4 || position > file.Length - size)
        {
          return false;
        }

        position += size;
      }

      bool unicode = (flags & 0x80) != 0;
      int[] bits = [0x4, 0x8, 0x10, 0x20, 0x40];
      foreach (int bit in bits)
      {
        if ((flags & bit) == 0)
        {
          continue;
        }

        if (position > file.Length - 2)
        {
          return false;
        }

        int count = ReadU16(file, position);
        position += 2;
        int bytes = unicode ? count * 2 : count;
        if (bytes < 0 || position > file.Length - bytes)
        {
          return false;
        }

        if (bit == 0x40)
        {
          iconPath = (unicode
            ? Encoding.Unicode.GetString(file, position, bytes)
            : Encoding.Latin1.GetString(file, position, bytes)).Trim();
          return iconPath.Length > 0;
        }

        position += bytes;
      }
    }
    catch (IOException)
    {
      return false;
    }
    catch (ArgumentException)
    {
      return false;
    }

    return false;
  }

  private static string? LayoutFile(string layout, string iconPath)
  {
    string text = iconPath.Replace('/', '\\').Trim().Trim('"');
    int packaged = text.IndexOf(@"\VFS\", StringComparison.OrdinalIgnoreCase);
    if (packaged >= 0 && Exists(layout, text[(packaged + 1)..]))
    {
      return text[(packaged + 1)..];
    }

    (string Prefix, string[] Roots)[] roots =
    [
      (@"\Program Files (x86)\Common Files\", ["ProgramFilesCommonX86"]),
      (@"\Program Files\Common Files\", ["ProgramFilesCommonX86", "ProgramFilesCommonX64"]),
      (@"\Program Files (x86)\", ["ProgramFilesX86"]),
      (@"\Program Files\", ["ProgramFilesX86", "ProgramFilesX64"]),
      (@"\Windows\SysWOW64\", ["SystemX86"]),
      (@"\Windows\System32\", ["SystemX86", "SystemX64"]),
      (@"\Windows\", ["Windows"]),
    ];
    foreach ((string prefix, string[] candidates) in roots)
    {
      int at = text.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
      if (at < 0)
      {
        continue;
      }

      string rest = text[(at + prefix.Length)..];
      foreach (string root in candidates)
      {
        string relative = Path.Combine("VFS", root, rest);
        if (Exists(layout, relative))
        {
          return relative;
        }
      }
    }

    return null;
  }

  private static bool Exists(string layout, string relative)
  {
    return File.Exists(Path.Combine(layout, relative));
  }

  private static int ReadU16(byte[] file, int offset)
  {
    return file[offset] | (file[offset + 1] << 8);
  }

  private static int ReadU32(byte[] file, int offset)
  {
    return file[offset] | (file[offset + 1] << 8) | (file[offset + 2] << 16) | (file[offset + 3] << 24);
  }

  private static Dictionary<string, string> ReadLaunchers(string? psfDirectory)
  {
    Dictionary<string, string> launchers = new(StringComparer.OrdinalIgnoreCase);
    if (string.IsNullOrWhiteSpace(psfDirectory))
    {
      return launchers;
    }

    string path = Path.Combine(psfDirectory, "config.json");
    if (!File.Exists(path))
    {
      return launchers;
    }

    try
    {
      using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
      if (!document.RootElement.TryGetProperty("applications", out JsonElement applications))
      {
        return launchers;
      }

      foreach (JsonElement application in applications.EnumerateArray())
      {
        if (application.TryGetProperty("id", out JsonElement id) && application.TryGetProperty("executable", out JsonElement executable))
        {
          string? name = id.GetString();
          string? file = executable.GetString();
          if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(file))
          {
            launchers[name] = file;
          }
        }
      }
    }
    catch (JsonException)
    {
    }
    catch (IOException)
    {
    }

    return launchers;
  }

  private static IEnumerable<string> LogoAttributes(XmlElement application)
  {
    foreach (XmlElement element in application.SelectNodes(".//*[local-name()='VisualElements' or local-name()='DefaultTile']")!)
    {
      foreach (XmlAttribute attribute in element.Attributes)
      {
        if (attribute.LocalName.EndsWith("Logo", StringComparison.Ordinal) && attribute.Value.Contains("Assets", StringComparison.OrdinalIgnoreCase))
        {
          yield return attribute.Value;
        }
      }
    }
  }

  private static string? ChildText(XmlNode parent, string localName)
  {
    XmlNode? child = parent.SelectSingleNode(".//*[local-name()='" + localName + "']");
    return child?.InnerText.Trim();
  }
}
