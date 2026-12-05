namespace SixPack.Core.Matching;

public class InstalledWindowsFiles
{
  public virtual IEnumerable<string> Candidates(string relativePath)
  {
    string leaf = Path.GetFileName(relativePath);
    string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    yield return Path.Combine(windows, "SysWOW64", leaf);
    yield return Path.Combine(Environment.SystemDirectory, leaf);
    yield return Path.Combine(windows, leaf);
  }
}
