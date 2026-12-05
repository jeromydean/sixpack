namespace SixPack.Core.Matching;

public static class InstalledIniText
{
  public static string Apply(string relativePath, string text)
  {
    string normalized = relativePath.Replace('\\', '/');
    if (normalized.EndsWith("/vmodeler/ROSE.INI", StringComparison.OrdinalIgnoreCase))
    {
      return AddRoseVisibility(text);
    }

    if (normalized.EndsWith("/VSS/srcsafe.ini", StringComparison.OrdinalIgnoreCase)
      && normalized.Contains("/template/", StringComparison.OrdinalIgnoreCase) == false)
    {
      return AddSourceSafeImages(text);
    }

    return text;
  }

  private static string AddRoseVisibility(string text)
  {
    const string line = "VisibilityAsIcons=Yes";
    if (text.Contains(line, StringComparison.Ordinal))
    {
      return text;
    }

    const string anchor = "TimeStampLog=Yes\r\n";
    int at = text.IndexOf(anchor, StringComparison.Ordinal);
    if (at < 0)
    {
      return text;
    }

    return text.Insert(at + anchor.Length, line + "\r\n");
  }

  private static string AddSourceSafeImages(string text)
  {
    const string images = "Img_File = HTMLFILE.GIF\r\nImg_Folder = FOLDER.GIF\r\n";
    if (text.Contains("Img_File = HTMLFILE.GIF", StringComparison.Ordinal))
    {
      return text;
    }

    if (text.EndsWith("\r\n", StringComparison.Ordinal))
    {
      return text + images;
    }

    return text + "\r\n" + images;
  }
}
