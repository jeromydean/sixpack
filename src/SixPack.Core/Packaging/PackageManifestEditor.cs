using System.Xml;

namespace SixPack.Core.Packaging;

public static class PackageManifestEditor
{
  public static void Write(Stream template, string destination, string? publisher, string? version = null)
  {
    string? normalizedVersion = string.IsNullOrWhiteSpace(version) ? null : PackageVersion.Normalize(version);
    if (string.IsNullOrWhiteSpace(publisher) && normalizedVersion is null)
    {
      using FileStream copy = File.Create(destination);
      template.CopyTo(copy);
      return;
    }

    XmlDocument document = new();
    document.PreserveWhitespace = true;
    document.Load(template);
    XmlNode? identity = document.SelectSingleNode("//*[local-name()='Identity']");
    if (identity is XmlElement element)
    {
      if (!string.IsNullOrWhiteSpace(publisher))
      {
        element.SetAttribute("Publisher", publisher.Trim());
      }

      if (normalizedVersion is not null)
      {
        element.SetAttribute("Version", normalizedVersion);
      }
    }

    if (!string.IsNullOrWhiteSpace(publisher))
    {
      XmlNode? display = document.SelectSingleNode("//*[local-name()='PublisherDisplayName']");
      if (display is not null)
      {
        display.InnerText = DisplayName(publisher);
      }
    }

    document.Save(destination);
  }

  public static string DisplayName(string publisher)
  {
    string text = publisher.Trim();
    int cn = text.IndexOf("CN=", StringComparison.OrdinalIgnoreCase);
    if (cn >= 0)
    {
      text = text[(cn + 3)..];
    }

    if (text.StartsWith('"'))
    {
      int end = text.IndexOf('"', 1);
      if (end > 1)
      {
        return text[1..end];
      }
    }

    int comma = text.IndexOf(',');
    if (comma > 0)
    {
      text = text[..comma];
    }

    text = text.Trim();
    return text.Length == 0 ? publisher.Trim() : text;
  }
}
