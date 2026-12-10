using System.Collections.ObjectModel;
using System.Security.Cryptography;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SixPack.Core.Certificates;
using SixPack.Core.Packaging;
using SixPack.Core.Settings;
using SixPack.Services;

namespace SixPack.ViewModels;

public partial class BuildViewModel : ViewModelBase
{
  private const int LogCap = 8000;
  private const int LogKeep = 6000;

  private readonly IPackageBuilder _builder;
  private readonly ICertificateService _certificates;
  private readonly SourcesViewModel _sources;
  private readonly CertificateViewModel _certificate;
  private readonly IDialogService _dialogs;
  private readonly ISettingsStore _settings;
  private readonly List<BuildLogLine> _lines = [];

  public BuildViewModel(IPackageBuilder builder, ICertificateService certificates, SourcesViewModel sources, CertificateViewModel certificate, IDialogService dialogs, ISettingsStore settings)
  {
    _builder = builder;
    _certificates = certificates;
    _sources = sources;
    _certificate = certificate;
    _dialogs = dialogs;
    _settings = settings;
    OutputDirectory = Path.Combine(
      Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
      "SixPack",
      "build");
  }

  public ObservableCollection<BuildLogLine> Log { get; } = [];

  public event EventHandler? TailRequested;

  [ObservableProperty]
  [NotifyCanExecuteChangedFor(nameof(BuildCommand))]
  private bool _isBusy;

  [ObservableProperty]
  private string _outputDirectory = "";

  [ObservableProperty]
  private string _version = PackageVersion.Default;

  [ObservableProperty]
  private string _status = "SixPack copies a complete match into a package layout, then packs and signs it. Add the discs on Sources and a certificate on the previous step.";

  [ObservableProperty]
  private string _filter = "";

  [ObservableProperty]
  private bool _wrapLog = true;

  [ObservableProperty]
  private bool _isFollowing = true;

  [ObservableProperty]
  private int _unread;

  public bool HasLog => Log.Count > 0;

  public string LineCountText
  {
    get
    {
      if (string.IsNullOrWhiteSpace(Filter))
      {
        return _lines.Count == 1 ? "1 line" : $"{_lines.Count:N0} lines";
      }

      return $"{Log.Count:N0} of {_lines.Count:N0}";
    }
  }

  public string FollowText
  {
    get
    {
      if (IsFollowing)
      {
        return "Following";
      }

      if (Unread > 0)
      {
        return $"Latest ({Unread:N0})";
      }

      return "Latest";
    }
  }

  public string Export(IReadOnlyList<BuildLogLine> selected)
  {
    IEnumerable<BuildLogLine> rows = selected.Count > 0 ? selected : Log;
    return string.Join(Environment.NewLine, rows.Select(line => $"{line.Time}  {line.Text}"));
  }

  [RelayCommand]
  private void ToggleWrap()
  {
    WrapLog = !WrapLog;
  }

  [RelayCommand]
  private void ClearLog()
  {
    _lines.Clear();
    Log.Clear();
    Unread = 0;
    NotifyLogCounts();
  }

  [RelayCommand(CanExecute = nameof(CanBuild))]
  private async Task BuildAsync()
  {
    IsBusy = true;
    ClearLog();
    IsFollowing = true;
    AddLog("Starting the layout.", isError: false, headline: true);
    TailRequested?.Invoke(this, EventArgs.Empty);
    try
    {
      string output = OutputDirectory;
      string version = PackageVersion.Normalize(Version);
      string[] sources = _sources.Items.Select(item => item.Path).ToArray();
      string pfxPath = _certificate.PfxPath;
      string password = _certificate.Password;
      Progress<PackageProgress> progress = new(entry => AddLog(entry.Text, entry.IsError, entry.Headline));
      PackageBuildResult result = await Task.Run(() =>
      {
        string? publisher = null;
        string? pfx = null;
        string? signingPassword = null;
        if (!string.IsNullOrWhiteSpace(pfxPath))
        {
          signingPassword = password;
          if (string.IsNullOrWhiteSpace(signingPassword))
          {
            string passwordFile = Path.ChangeExtension(pfxPath, ".password");
            if (File.Exists(passwordFile))
            {
              signingPassword = File.ReadAllText(passwordFile).Trim();
            }
          }

          if (!string.IsNullOrWhiteSpace(signingPassword))
          {
            CertificateInfo info = _certificates.Load(pfxPath, signingPassword);
            publisher = info.Subject;
            pfx = info.PfxPath;
          }
        }

        PackageBuildRequest request = new(sources, output, publisher, pfx, signingPassword, Version: version, EnabledOptions: _settings.EnabledOptions);
        return _builder.Build(request, progress);
      });
      AddLog(result.Message, isError: false, headline: true);
      if (!string.IsNullOrWhiteSpace(result.PackagePath))
      {
        bool signed = result.Message.Contains("Signed ", StringComparison.Ordinal);
        await _dialogs.ShowPackageReadyAsync(result.PackagePath, signed);
      }
    }
    catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or CryptographicException or ArgumentException)
    {
      AddLog(ex.Message, isError: true, headline: true);
    }
    finally
    {
      IsBusy = false;
    }
  }

  private bool CanBuild()
  {
    return !IsBusy;
  }

  partial void OnFilterChanged(string value)
  {
    Refill();
  }

  partial void OnIsFollowingChanged(bool value)
  {
    OnPropertyChanged(nameof(FollowText));
  }

  partial void OnUnreadChanged(int value)
  {
    OnPropertyChanged(nameof(FollowText));
  }

  private void AddLog(string text, bool isError, bool headline)
  {
    if (string.IsNullOrWhiteSpace(text))
    {
      return;
    }

    BuildLogLine line = new(DateTime.Now.ToString("HH:mm:ss"), text, isError);
    _lines.Add(line);
    Trim();
    if (Matches(line))
    {
      Log.Add(line);
      if (!IsFollowing)
      {
        Unread++;
      }
    }

    if (headline || isError)
    {
      Status = text;
    }

    NotifyLogCounts();
  }

  private void Trim()
  {
    if (_lines.Count <= LogCap)
    {
      return;
    }

    int drop = _lines.Count - LogKeep;
    HashSet<BuildLogLine> removed = new(_lines.GetRange(0, drop));
    _lines.RemoveRange(0, drop);
    for (int index = Log.Count - 1; index >= 0; index--)
    {
      if (removed.Contains(Log[index]))
      {
        Log.RemoveAt(index);
      }
    }
  }

  private void Refill()
  {
    Log.Clear();
    foreach (BuildLogLine line in _lines)
    {
      if (Matches(line))
      {
        Log.Add(line);
      }
    }

    NotifyLogCounts();
  }

  private bool Matches(BuildLogLine line)
  {
    if (string.IsNullOrWhiteSpace(Filter))
    {
      return true;
    }

    string filter = Filter.Trim();
    return line.Text.Contains(filter, StringComparison.OrdinalIgnoreCase)
      || line.Time.Contains(filter, StringComparison.OrdinalIgnoreCase);
  }

  private void NotifyLogCounts()
  {
    OnPropertyChanged(nameof(LineCountText));
    OnPropertyChanged(nameof(HasLog));
  }
}

public sealed class BuildLogLine
{
  public BuildLogLine(string time, string text, bool isError)
  {
    Time = time;
    Text = text;
    IsError = isError;
  }

  public string Time { get; }

  public string Text { get; }

  public bool IsError { get; }
}
