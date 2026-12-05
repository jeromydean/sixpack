using SixPack.Core.Hashing;
using SixPack.Core.Inventory;
using SixPack.Core.Sources;

namespace SixPack.Core.Matching;

public sealed class MatchService : IMatchService
{
  private readonly ISourceOpener _sources;
  private readonly IFileHasher _hasher;
  private readonly IInventory _inventory;

  public MatchService(ISourceOpener sources, IFileHasher hasher, IInventory inventory)
  {
    _sources = sources;
    _hasher = hasher;
    _inventory = inventory;
  }

  public MatchResult Match(IReadOnlyList<string> sourcePaths, IProgress<MatchProgress>? progress = null, CancellationToken cancellationToken = default)
  {
    if (!_inventory.IsPublished || _inventory.Entries.Count == 0)
    {
      return MatchResult.Unpublished(sourcePaths.Count);
    }

    Dictionary<string, Queue<InventoryEntry>> remaining = new(StringComparer.OrdinalIgnoreCase);
    foreach (InventoryEntry entry in _inventory.Entries)
    {
      if (!remaining.TryGetValue(entry.Sha256, out Queue<InventoryEntry>? queue))
      {
        queue = new Queue<InventoryEntry>();
        remaining.Add(entry.Sha256, queue);
      }

      queue.Enqueue(entry);
    }

    List<InventoryEntry> found = [];
    List<string> unexpected = [];
    int completed = 0;
    int foundRequired = 0;
    long lastReport = 0;
    foreach (string sourcePath in sourcePaths)
    {
      cancellationToken.ThrowIfCancellationRequested();
      progress?.Report(new MatchProgress($"Opening {Path.GetFileName(sourcePath)}", completed, -1, foundRequired));
      _sources.ReadEach(sourcePath, (file, stream) =>
      {
        cancellationToken.ThrowIfCancellationRequested();
        string hash = _hasher.Hash(stream);
        if (remaining.TryGetValue(hash, out Queue<InventoryEntry>? queue) && queue.Count > 0)
        {
          InventoryEntry match = queue.Dequeue();
          found.Add(match);
          if (match.Required)
          {
            foundRequired++;
          }
        }
        else
        {
          unexpected.Add(file.RelativePath);
        }

        completed++;
        Report(file.RelativePath, force: false);
      }, (file, notice) =>
      {
        cancellationToken.ThrowIfCancellationRequested();
        Report(file.RelativePath, force: notice == SourceReadNotice.Archive);
      });
    }

    List<InventoryEntry> missing = [];
    foreach (Queue<InventoryEntry> queue in remaining.Values)
    {
      while (queue.Count > 0)
      {
        missing.Add(queue.Dequeue());
      }
    }

    List<InventoryEntry> missingRequired = missing.Where(entry => entry.Required).ToList();
    int requiredCount = _inventory.Entries.Count(entry => entry.Required);
    int foundRequiredCount = found.Count(entry => entry.Required);
    string message = missingRequired.Count == 0
      ? "Every required file was found."
      : $"{missingRequired.Count} required file{(missingRequired.Count == 1 ? "" : "s")} still missing.";

    return new MatchResult(
      InventoryPublished: true,
      Message: message,
      SourceCount: sourcePaths.Count,
      RequiredCount: requiredCount,
      FoundRequiredCount: foundRequiredCount,
      Found: found,
      Missing: missingRequired,
      Unexpected: unexpected);

    void Report(string detail, bool force)
    {
      long now = Environment.TickCount64;
      if (!force && now - lastReport < 200)
      {
        return;
      }

      lastReport = now;
      progress?.Report(new MatchProgress(detail, completed, 0, foundRequired));
    }
  }
}
