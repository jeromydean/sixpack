namespace SixPack.Core.Certificates;

public sealed record NewCertificateRequest(
  string Subject,
  string FriendlyName,
  string PfxPath,
  string? Password,
  bool ReplaceExisting);

public sealed record CertificateInfo(
  string Subject,
  string Thumbprint,
  string PfxPath,
  string CerPath,
  string? PasswordPath,
  bool PasswordGenerated);

public interface ICertificateService
{
  bool IsValidSubject(string subject);

  CertificateInfo Create(NewCertificateRequest request);

  CertificateInfo Load(string pfxPath, string password);

  void TrustCurrentUser(string pfxPath, string password);
}
