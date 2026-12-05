namespace SixPack.Core.Hashing;

public interface IFileHasher
{
  string Hash(Stream stream);
}
