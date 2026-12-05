using SixPack.Core.Inventory;

namespace SixPack.Core.Matching;

public sealed record MatchResult(
  bool InventoryPublished,
  string Message,
  int SourceCount,
  int RequiredCount,
  int FoundRequiredCount,
  IReadOnlyList<InventoryEntry> Found,
  IReadOnlyList<InventoryEntry> Missing,
  IReadOnlyList<string> Unexpected)
{
  public static MatchResult Unpublished(int sourceCount)
  {
    return new MatchResult(
      InventoryPublished: false,
      Message: "The catalog is not published yet. SixPack can see your sources, but it has nothing to compare them to.",
      SourceCount: sourceCount,
      RequiredCount: 0,
      FoundRequiredCount: 0,
      Found: [],
      Missing: [],
      Unexpected: []);
  }
}

public sealed record MatchProgress(string Detail, int Completed, int Total, int FoundRequired);

public interface IMatchService
{
  event EventHandler? RememberedCleared;

  MatchResult Match(IReadOnlyList<string> sourcePaths, IProgress<MatchProgress>? progress = null, CancellationToken cancellationToken = default);

  void ClearRemembered();
}
