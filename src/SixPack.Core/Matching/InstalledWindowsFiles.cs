namespace SixPack.Core.Matching;

public class InstalledWindowsFiles
{
  public static bool IsControlBackup(string relativePath)
  {
    string name = Path.GetFileName(relativePath);
    string normalized = relativePath.Replace('\\', '/');
    return normalized.Contains("Controls_Backup/", StringComparison.OrdinalIgnoreCase)
      && (name.Equals("comctl32.dll", StringComparison.OrdinalIgnoreCase)
        || name.Equals("comdlg32.dll", StringComparison.OrdinalIgnoreCase));
  }

  public virtual IEnumerable<string> Candidates(string relativePath)
  {
    string leaf = Path.GetFileName(relativePath);
    string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    yield return Path.Combine(windows, "SysWOW64", leaf);
    yield return Path.Combine(Environment.SystemDirectory, leaf);
    yield return Path.Combine(windows, leaf);
  }

  public virtual string? ControlBackup(string relativePath)
  {
    if (!IsControlBackup(relativePath))
    {
      return null;
    }

    string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    return Path.Combine(windows, "SysWOW64", Path.GetFileName(relativePath));
  }
}
