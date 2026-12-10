using System.Text.Json;
using SixPack.Core.Options;

namespace SixPack.Core.Settings;

public sealed class JsonSettingsStore : ISettingsStore
{
  private static readonly JsonSerializerOptions JsonOptions = new()
  {
    WriteIndented = true,
  };

  private readonly string _path;
  private readonly Lock _gate = new();
  private SettingsModel _model;

  public JsonSettingsStore(string path)
  {
    _path = path;
    _model = Read();
  }

  public IReadOnlyList<string> Sources
  {
    get
    {
      lock (_gate)
      {
        return _model.Sources.ToArray();
      }
    }
  }

  public string? CertificatePath
  {
    get
    {
      lock (_gate)
      {
        return _model.CertificatePath;
      }
    }
  }

  public void SaveSources(IReadOnlyList<string> sources)
  {
    lock (_gate)
    {
      _model.Sources = sources.ToList();
      Write();
    }
  }

  public IReadOnlySet<string> EnabledOptions
  {
    get
    {
      lock (_gate)
      {
        return ReadEnabled();
      }
    }
  }

  public void SaveCertificatePath(string? path)
  {
    lock (_gate)
    {
      _model.CertificatePath = path;
      Write();
    }
  }

  public void SaveEnabledOptions(IReadOnlyCollection<string> ids)
  {
    lock (_gate)
    {
      HashSet<string> enabled = new(ids, StringComparer.OrdinalIgnoreCase);
      _model.EnabledOptions = enabled.ToList();
      _model.MouseWheelAddin = enabled.Contains(PackageOptions.MouseWheelId);
      Write();
    }
  }

  private HashSet<string> ReadEnabled()
  {
    if (_model.EnabledOptions is not null)
    {
      return new HashSet<string>(_model.EnabledOptions, StringComparer.OrdinalIgnoreCase);
    }

    HashSet<string> migrated = new(StringComparer.OrdinalIgnoreCase);
    if (_model.MouseWheelAddin)
    {
      migrated.Add(PackageOptions.MouseWheelId);
    }

    return migrated;
  }

  private SettingsModel Read()
  {
    if (!File.Exists(_path))
    {
      return new SettingsModel();
    }

    try
    {
      string json = File.ReadAllText(_path);
      return JsonSerializer.Deserialize<SettingsModel>(json, JsonOptions) ?? new SettingsModel();
    }
    catch (JsonException)
    {
      return new SettingsModel();
    }
  }

  private void Write()
  {
    string? directory = Path.GetDirectoryName(_path);
    if (!string.IsNullOrEmpty(directory))
    {
      Directory.CreateDirectory(directory);
    }

    File.WriteAllText(_path, JsonSerializer.Serialize(_model, JsonOptions));
  }

  private sealed class SettingsModel
  {
    public List<string> Sources { get; set; } = [];

    public string? CertificatePath { get; set; }

    public bool MouseWheelAddin { get; set; }

    public List<string>? EnabledOptions { get; set; }
  }
}
