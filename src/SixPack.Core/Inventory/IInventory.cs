namespace SixPack.Core.Inventory;

public sealed record InventoryEntry(string RelativePath, string Sha256, long Size, bool Required);

public interface IInventory
{
  bool IsPublished { get; }

  IReadOnlyList<InventoryEntry> Entries { get; }
}
