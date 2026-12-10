namespace SixPack.Core.Settings;

public interface ISettingsStore
{
  IReadOnlyList<string> Sources { get; }

  string? CertificatePath { get; }

  IReadOnlySet<string> EnabledOptions { get; }

  void SaveSources(IReadOnlyList<string> sources);

  void SaveCertificatePath(string? path);

  void SaveEnabledOptions(IReadOnlyCollection<string> ids);
}
