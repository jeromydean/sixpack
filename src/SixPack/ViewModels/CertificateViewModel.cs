using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SixPack.Core.Certificates;
using SixPack.Core.Settings;
using SixPack.Services;

namespace SixPack.ViewModels;

public partial class CertificateViewModel : ViewModelBase
{
  private readonly ICertificateService _certificates;
  private readonly ISettingsStore _settings;
  private readonly IDialogService _dialogs;

  public CertificateViewModel(ICertificateService certificates, ISettingsStore settings, IDialogService dialogs)
  {
    _certificates = certificates;
    _settings = settings;
    _dialogs = dialogs;
    if (!string.IsNullOrWhiteSpace(settings.CertificatePath))
    {
      PfxPath = settings.CertificatePath;
    }
  }

  [ObservableProperty]
  [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
  private string _subject = "";

  [ObservableProperty]
  private string _friendlyName = "SixPack code signing";

  [ObservableProperty]
  [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
  [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
  [NotifyCanExecuteChangedFor(nameof(TrustCommand))]
  private string _pfxPath = "";

  [ObservableProperty]
  [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
  [NotifyCanExecuteChangedFor(nameof(TrustCommand))]
  private string _password = "";

  [ObservableProperty]
  private bool _replaceExisting;

  [ObservableProperty]
  private string _status = "Enter a name for the subject. SixPack uses it as the package publisher.";

  [ObservableProperty]
  private string _thumbprint = "";

  [ObservableProperty]
  private string _cerPath = "";

  [ObservableProperty]
  private string _passwordPath = "";

  [ObservableProperty]
  [NotifyCanExecuteChangedFor(nameof(TrustCommand))]
  private bool _hasCertificate;

  [RelayCommand]
  private async Task BrowseNewAsync()
  {
    string? path = await _dialogs.PickSaveFileAsync("Save the signing certificate", "sixpack.pfx", new DialogFileType("Certificate", ["*.pfx"]));
    if (path is null)
    {
      return;
    }

    PfxPath = path;
  }

  [RelayCommand]
  private async Task BrowseExistingAsync()
  {
    IReadOnlyList<string> paths = await _dialogs.PickFilesAsync("Choose a PFX", [new DialogFileType("Certificate", ["*.pfx"])]);
    if (paths.Count == 0)
    {
      return;
    }

    PfxPath = paths[0];
    HasCertificate = false;
  }

  [RelayCommand]
  private void ReadPasswordFile()
  {
    if (string.IsNullOrWhiteSpace(PfxPath))
    {
      Status = "Choose a PFX first.";
      return;
    }

    string path = Path.ChangeExtension(PfxPath, ".password");
    if (!File.Exists(path))
    {
      Status = "No password file sits beside that PFX.";
      return;
    }

    Password = File.ReadAllText(path).Trim();
    Status = "Password read from the file beside the PFX.";
  }

  [RelayCommand(CanExecute = nameof(CanCreate))]
  private async Task CreateAsync()
  {
    try
    {
      NewCertificateRequest request = new(Subject, FriendlyName, PfxPath, string.IsNullOrWhiteSpace(Password) ? null : Password, ReplaceExisting);
      CertificateInfo info = await Task.Run(() => _certificates.Create(request));
      Apply(info);
      if (info.PasswordGenerated)
      {
        Password = File.ReadAllText(info.PasswordPath!).Trim();
      }

      Status = info.PasswordGenerated
        ? "Certificate created. The generated password was written beside the PFX."
        : "Certificate created.";
    }
    catch (InvalidOperationException ex)
    {
      Status = ex.Message;
    }
    catch (IOException ex)
    {
      Status = ex.Message;
    }
    catch (UnauthorizedAccessException ex)
    {
      Status = ex.Message;
    }
  }

  [RelayCommand(CanExecute = nameof(CanLoad))]
  private async Task LoadAsync()
  {
    try
    {
      string path = PfxPath;
      string password = Password;
      CertificateInfo info = await Task.Run(() => _certificates.Load(path, password));
      Apply(info);
      Status = "Certificate opened.";
    }
    catch (InvalidOperationException ex)
    {
      Status = ex.Message;
      HasCertificate = false;
    }
  }

  [RelayCommand(CanExecute = nameof(CanTrust))]
  private async Task TrustAsync()
  {
    try
    {
      string path = PfxPath;
      string password = Password;
      await Task.Run(() => _certificates.TrustCurrentUser(path, password));
      Status = "The public certificate is in your Trusted People store. Trusting the machine store needs an elevated process, which SixPack does not do.";
    }
    catch (InvalidOperationException ex)
    {
      Status = ex.Message;
    }
    catch (System.Security.Cryptography.CryptographicException)
    {
      Status = "Could not open the PFX. Check the password.";
    }
    catch (UnauthorizedAccessException ex)
    {
      Status = ex.Message;
    }
  }

  private bool CanCreate()
  {
    return _certificates.IsValidSubject(Subject) && !string.IsNullOrWhiteSpace(PfxPath);
  }

  private bool CanLoad()
  {
    return !string.IsNullOrWhiteSpace(PfxPath) && !string.IsNullOrWhiteSpace(Password);
  }

  private bool CanTrust()
  {
    return HasCertificate && !string.IsNullOrWhiteSpace(PfxPath) && !string.IsNullOrWhiteSpace(Password);
  }

  private void Apply(CertificateInfo info)
  {
    PfxPath = info.PfxPath;
    Subject = info.Subject;
    Thumbprint = info.Thumbprint;
    CerPath = info.CerPath;
    PasswordPath = info.PasswordPath ?? "";
    HasCertificate = true;
    _settings.SaveCertificatePath(info.PfxPath);
  }
}
