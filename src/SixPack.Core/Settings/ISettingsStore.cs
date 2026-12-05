namespace SixPack.Core.Settings;

public interface ISettingsStore
{
  IReadOnlyList<string> Sources { get; }

  string? CertificatePath { get; }

  void SaveSources(IReadOnlyList<string> sources);

  void SaveCertificatePath(string? path);
}
