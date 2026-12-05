using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

namespace SixPack.Core.Certificates;

public sealed class CertificateService : ICertificateService
{
  private const string PasswordAlphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
  private static readonly Regex SubjectPattern = new(
    @"(^|,)\s*CN=\s*\S",
    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

  public bool IsValidSubject(string subject)
  {
    return TryEnsureCommonName(subject, out _);
  }

  internal static bool TryEnsureCommonName(string subject, out string distinguishedName)
  {
    distinguishedName = "";
    if (string.IsNullOrWhiteSpace(subject))
    {
      return false;
    }

    string trimmed = subject.Trim();
    if (SubjectPattern.IsMatch(trimmed))
    {
      distinguishedName = trimmed;
      return true;
    }

    if (trimmed.Contains('='))
    {
      return false;
    }

    distinguishedName = "CN=" + QuoteCommonName(trimmed);
    return true;
  }

  public CertificateInfo Create(NewCertificateRequest request)
  {
    if (!TryEnsureCommonName(request.Subject, out string distinguishedName))
    {
      throw new InvalidOperationException("Enter a name for the certificate. SixPack uses it as the package publisher.");
    }

    string pfxPath = Path.GetFullPath(request.PfxPath.Trim());
    if (!pfxPath.EndsWith(".pfx", StringComparison.OrdinalIgnoreCase))
    {
      pfxPath += ".pfx";
    }

    if (File.Exists(pfxPath) && !request.ReplaceExisting)
    {
      throw new InvalidOperationException($"PFX already exists at {pfxPath}. Confirm replace to overwrite it.");
    }

    string? directory = Path.GetDirectoryName(pfxPath);
    if (string.IsNullOrEmpty(directory))
    {
      throw new InvalidOperationException("Choose a folder for the PFX.");
    }

    Directory.CreateDirectory(directory);

    bool generated = string.IsNullOrWhiteSpace(request.Password);
    string password = generated ? CreatePassword() : request.Password!;
    string cerPath = Path.ChangeExtension(pfxPath, ".cer");
    string? passwordPath = generated ? Path.ChangeExtension(pfxPath, ".password") : null;
    string friendlyName = string.IsNullOrWhiteSpace(request.FriendlyName)
      ? "SixPack code signing"
      : request.FriendlyName.Trim();

    byte[] pfxBytes;
    byte[] cerBytes;
    string subject;
    string thumbprint;
    using (RSA rsa = RSA.Create(2048))
    {
      CertificateRequest certificateRequest = new(
        distinguishedName,
        rsa,
        HashAlgorithmName.SHA256,
        RSASignaturePadding.Pkcs1);
      certificateRequest.CertificateExtensions.Add(
        new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
      OidCollection usages = new()
      {
        new Oid("1.3.6.1.5.5.7.3.3"),
      };
      certificateRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(usages, critical: false));
      certificateRequest.CertificateExtensions.Add(
        new X509BasicConstraintsExtension(false, false, 0, critical: true));

      DateTimeOffset notBefore = DateTimeOffset.UtcNow;
      using (X509Certificate2 certificate = certificateRequest.CreateSelfSigned(notBefore, notBefore.AddYears(5)))
      {
        if (OperatingSystem.IsWindows())
        {
          certificate.FriendlyName = friendlyName;
        }
        pfxBytes = certificate.ExportPkcs12(
          new PbeParameters(PbeEncryptionAlgorithm.TripleDes3KeyPkcs12, HashAlgorithmName.SHA1, 2000),
          password);
        cerBytes = certificate.Export(X509ContentType.Cert);
        subject = certificate.Subject;
        thumbprint = certificate.Thumbprint;
      }
    }

    string tempPfx = Path.Combine(directory, "." + Path.GetFileName(pfxPath) + "." + Guid.NewGuid().ToString("n") + ".tmp");
    string tempCer = Path.Combine(directory, "." + Path.GetFileName(cerPath) + "." + Guid.NewGuid().ToString("n") + ".tmp");
    try
    {
      File.WriteAllBytes(tempPfx, pfxBytes);
      File.WriteAllBytes(tempCer, cerBytes);
      File.Move(tempPfx, pfxPath, overwrite: true);
      File.Move(tempCer, cerPath, overwrite: true);
      if (passwordPath is not null)
      {
        File.WriteAllText(passwordPath, password, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
      }
    }
    catch
    {
      if (File.Exists(tempPfx))
      {
        File.Delete(tempPfx);
      }

      if (File.Exists(tempCer))
      {
        File.Delete(tempCer);
      }

      throw;
    }

    return new CertificateInfo(subject, thumbprint, pfxPath, cerPath, passwordPath, generated);
  }

  public CertificateInfo Load(string pfxPath, string password)
  {
    if (string.IsNullOrWhiteSpace(password))
    {
      throw new InvalidOperationException("Enter the PFX password.");
    }

    string fullPath = Path.GetFullPath(pfxPath);
    X509Certificate2 certificate;
    try
    {
      certificate = X509CertificateLoader.LoadPkcs12FromFile(fullPath, password, X509KeyStorageFlags.EphemeralKeySet);
    }
    catch (CryptographicException)
    {
      throw new InvalidOperationException("Could not open the PFX. Check the password.");
    }

    using (certificate)
    {
      if (!certificate.HasPrivateKey)
      {
        throw new InvalidOperationException("This PFX does not contain a private key.");
      }

      if (!IsValidSubject(certificate.Subject))
      {
        throw new InvalidOperationException("This certificate subject has no CN= name, so it cannot be an MSIX Publisher.");
      }

      return new CertificateInfo(
        certificate.Subject,
        certificate.Thumbprint,
        fullPath,
        Path.ChangeExtension(fullPath, ".cer"),
        null,
        false);
    }
  }

  public void TrustCurrentUser(string pfxPath, string password)
  {
    if (string.IsNullOrWhiteSpace(password))
    {
      throw new InvalidOperationException("Enter the PFX password before trusting it.");
    }

    using (X509Certificate2 certificate = X509CertificateLoader.LoadPkcs12FromFile(
      Path.GetFullPath(pfxPath),
      password,
      X509KeyStorageFlags.EphemeralKeySet))
    {
      byte[] publicBytes = certificate.Export(X509ContentType.Cert);
      using (X509Certificate2 publicCert = X509CertificateLoader.LoadCertificate(publicBytes))
      using (X509Store store = new(StoreName.TrustedPeople, StoreLocation.CurrentUser))
      {
        store.Open(OpenFlags.ReadWrite);
        X509Certificate2Collection existing = store.Certificates.Find(
          X509FindType.FindByThumbprint,
          publicCert.Thumbprint,
          validOnly: false);
        if (existing.Count == 0)
        {
          store.Add(publicCert);
        }
      }
    }
  }

  private static string QuoteCommonName(string name)
  {
    if (name.IndexOfAny([',', '+', '<', '>', '#', ';', '"', '\\']) < 0)
    {
      return name;
    }

    return "\"" + name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
  }

  private static string CreatePassword()
  {
    char[] chars = new char[32];
    byte[] bytes = RandomNumberGenerator.GetBytes(chars.Length);
    for (int i = 0; i < chars.Length; i++)
    {
      chars[i] = PasswordAlphabet[bytes[i] % PasswordAlphabet.Length];
    }

    return new string(chars);
  }
}
