namespace SixPack.Core.Inventory;

public sealed class UnpublishedInventory : IInventory
{
  public bool IsPublished => false;

  public IReadOnlyList<InventoryEntry> Entries { get; } = [];
}
