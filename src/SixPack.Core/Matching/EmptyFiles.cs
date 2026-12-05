using SixPack.Core.Inventory;

namespace SixPack.Core.Matching;

public static class EmptyFiles
{
  public const string Sha256 = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

  public static bool CanCreate(InventoryEntry entry)
  {
    return entry.Size == 0 && entry.Sha256.Equals(Sha256, StringComparison.OrdinalIgnoreCase);
  }

  public static bool IsEmptyHash(string hash)
  {
    return hash.Equals(Sha256, StringComparison.OrdinalIgnoreCase);
  }
}
