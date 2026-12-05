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
      foreach (string logo in LogoAttributes(application))
      {
        if (!written.Add(Path.GetFileName(logo)))
        {
          continue;
        }

        if (TryWrite(assetDirectory, logo, program, index: 0, resourceId: false))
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
