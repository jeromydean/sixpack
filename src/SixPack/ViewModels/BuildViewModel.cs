using System.Security.Cryptography;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SixPack.Core.Certificates;
using SixPack.Core.Packaging;

namespace SixPack.ViewModels;

public partial class BuildViewModel : ViewModelBase
{
  private readonly IPackageBuilder _builder;
  private readonly ICertificateService _certificates;
  private readonly SourcesViewModel _sources;
  private readonly CertificateViewModel _certificate;

  public BuildViewModel(IPackageBuilder builder, ICertificateService certificates, SourcesViewModel sources, CertificateViewModel certificate)
  {
    _builder = builder;
    _certificates = certificates;
    _sources = sources;
    _certificate = certificate;
    OutputDirectory = Path.Combine(
      Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
      "SixPack",
      "build");
  }

  [ObservableProperty]
  [NotifyCanExecuteChangedFor(nameof(BuildCommand))]
  private bool _isBusy;

  [ObservableProperty]
  private string _outputDirectory = "";

  [ObservableProperty]
  private string _status = "SixPack copies a complete match into a package layout, then packs and signs it. Add the discs on Sources and a certificate on the previous step.";

  [RelayCommand(CanExecute = nameof(CanBuild))]
  private async Task BuildAsync()
  {
    IsBusy = true;
    Status = "Starting the layout.";
    try
    {
      string output = OutputDirectory;
      string[] sources = _sources.Items.Select(item => item.Path).ToArray();
      string pfxPath = _certificate.PfxPath;
      string password = _certificate.Password;
      Progress<string> progress = new(text => Status = text);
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

        PackageBuildRequest request = new(sources, output, publisher, pfx, signingPassword);
        return _builder.Build(request, progress);
      });
      Status = result.Message;
    }
    catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or CryptographicException or ArgumentException)
    {
      Status = ex.Message;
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
}
