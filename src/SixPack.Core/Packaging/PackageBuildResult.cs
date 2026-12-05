using SixPack.Core.Inventory;

namespace SixPack.Core.Packaging;

public sealed record PackageBuildResult(
  string LayoutDirectory,
  string? PackagePath,
  string Message,
  int Written,
  IReadOnlyList<InventoryEntry> Missing);
