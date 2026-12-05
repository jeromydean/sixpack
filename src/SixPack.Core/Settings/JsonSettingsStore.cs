using System.Text.Json;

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

  public void SaveCertificatePath(string? path)
  {
    lock (_gate)
    {
      _model.CertificatePath = path;
      Write();
    }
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
  }
}
