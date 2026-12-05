using System.Security.Cryptography;

namespace SixPack.Core.Hashing;

public sealed class Sha256FileHasher : IFileHasher
{
  public string Hash(Stream stream)
  {
    byte[] hash = SHA256.HashData(stream);
    return Convert.ToHexString(hash).ToLowerInvariant();
  }
}
