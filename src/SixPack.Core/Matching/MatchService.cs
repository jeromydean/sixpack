using System.Runtime.ExceptionServices;
using SixPack.Core.Hashing;
using SixPack.Core.Inventory;
using SixPack.Core.Options;
using SixPack.Core.Sources;

namespace SixPack.Core.Matching;

public sealed class MatchService : IMatchService
{
  private const int MaxSourceWorkers = 4;
  private readonly ISourceOpener _sources;
  private readonly IFileHasher _hasher;
  private readonly IInventory _inventory;
  private readonly InstalledWindowsFiles _windows;
  private readonly Dictionary<string, SourceMemory> _memory = new(StringComparer.OrdinalIgnoreCase);
  private readonly object _memoryGate = new();
  private int _memoryGeneration;

  public MatchService(ISourceOpener sources, IFileHasher hasher, IInventory inventory)
    : this(sources, hasher, inventory, new InstalledWindowsFiles())
  {
  }

  internal MatchService(ISourceOpener sources, IFileHasher hasher, IInventory inventory, InstalledWindowsFiles windows)
  {
    _sources = sources;
    _hasher = hasher;
    _inventory = inventory;
    _windows = windows;
  }

  public event EventHandler? RememberedCleared;

  public void ClearRemembered()
  {
    lock (_memoryGate)
    {
      _memory.Clear();
      _memoryGeneration++;
    }

    RememberedCleared?.Invoke(this, EventArgs.Empty);
  }

  public MatchResult Match(IReadOnlyList<string> sourcePaths, IProgress<MatchProgress>? progress = null, CancellationToken cancellationToken = default, IReadOnlyCollection<string>? enabledOptions = null)
  {
    return Match(sourcePaths, progress, cancellationToken, PackageOptionSelection.For(enabledOptions));
  }

  internal MatchResult Match(IReadOnlyList<string> sourcePaths, IProgress<MatchProgress>? progress, CancellationToken cancellationToken, PackageOptionSelection selection)
  {
    if (!_inventory.IsPublished || _inventory.Entries.Count == 0)
    {
      return MatchResult.Unpublished(sourcePaths.Count);
    }

    Dictionary<string, Queue<InventoryEntry>> remaining = new(StringComparer.OrdinalIgnoreCase);
    List<InventoryEntry> found = [];
    int foundRequired = 0;
    int createdEmpty = 0;
    int createdSetup = 0;
    foreach (InventoryEntry entry in _inventory.Entries)
    {
      if (selection.Omits(entry.RelativePath))
      {
        continue;
      }

      InventoryEntry current = selection.Apply(entry);
      if (EmptyFiles.CanCreate(current))
      {
        if (current.Required)
        {
          found.Add(current);
          foundRequired++;
          createdEmpty++;
        }

        continue;
      }

      if (CreatedFiles.CanCreate(current))
      {
        found.Add(current);
        if (current.Required)
        {
          foundRequired++;
          createdSetup++;
        }

        continue;
      }

      if (!remaining.TryGetValue(current.Sha256, out Queue<InventoryEntry>? queue))
      {
        queue = new Queue<InventoryEntry>();
        remaining.Add(current.Sha256, queue);
      }

      queue.Enqueue(current);
    }

    DropRemovedSources(sourcePaths);
    int completed = 0;
    long lastReport = 0;
    object gate = new();
    List<PendingSource> pending = [];
    foreach (string sourcePath in sourcePaths)
    {
      cancellationToken.ThrowIfCancellationRequested();
      string key = Key(sourcePath);
      if (!TryStamp(sourcePath, out SourceStamp stamp))
      {
        pending.Add(new PendingSource(sourcePath, key, default, false));
        continue;
      }

      if (TryRecall(key, stamp, out IReadOnlyList<ObservedFile> remembered))
      {
        Replay(sourcePath, remembered);
        continue;
      }

      pending.Add(new PendingSource(sourcePath, key, stamp, true));
    }

    if (pending.Count <= 1)
    {
      foreach (PendingSource source in pending)
      {
        ReadSource(source);
      }
    }
    else
    {
      ParallelOptions options = new()
      {
        MaxDegreeOfParallelism = Math.Min(pending.Count, Math.Min(MaxSourceWorkers, Environment.ProcessorCount)),
        CancellationToken = cancellationToken,
      };
      try
      {
        Parallel.ForEach(pending, options, ReadSource);
      }
      catch (AggregateException ex)
      {
        ExceptionDispatchInfo.Capture(Unwrap(ex)).Throw();
      }
    }

    int creditedWindows = CreditInstalledWindows();
    int creditedBackups = CreditControlBackups();
    List<InventoryEntry> missing = [];
    foreach (Queue<InventoryEntry> queue in remaining.Values)
    {
      while (queue.Count > 0)
      {
        missing.Add(queue.Dequeue());
      }
    }

    List<InventoryEntry> missingRequired = missing.Where(entry => entry.Required).ToList();
    int requiredCount = 0;
    foreach (InventoryEntry entry in _inventory.Entries)
    {
      if (selection.Omits(entry.RelativePath))
      {
        continue;
      }

      if (selection.Apply(entry).Required)
      {
        requiredCount++;
      }
    }
    int foundRequiredCount = found.Count(entry => entry.Required);
    string message = missingRequired.Count == 0
      ? "Every required file was found."
      : $"{missingRequired.Count} required file{(missingRequired.Count == 1 ? "" : "s")} still missing.";
    if (createdEmpty > 0)
    {
      message += $" SixPack creates {createdEmpty:N0} zero-length file{(createdEmpty == 1 ? "" : "s")} instead of searching your sources for them.";
    }

    if (createdSetup > 0)
    {
      message += $" SixPack writes {createdSetup:N0} file{(createdSetup == 1 ? "" : "s")} instead of searching your sources for them.";
    }

    if (creditedWindows > 0)
    {
      message += $" Windows already has {creditedWindows:N0} matching file{(creditedWindows == 1 ? "" : "s")}.";
    }

    if (creditedBackups > 0)
    {
      message += $" Windows supplies {creditedBackups:N0} control backup{(creditedBackups == 1 ? "" : "s")} from SysWOW64.";
    }

    return new MatchResult(
      InventoryPublished: true,
      Message: message,
      SourceCount: sourcePaths.Count,
      RequiredCount: requiredCount,
      FoundRequiredCount: foundRequiredCount,
      Found: found,
      Missing: missingRequired);

    int CreditInstalledWindows()
    {
      List<InventoryEntry> waiting = [];
      foreach (Queue<InventoryEntry> queue in remaining.Values)
      {
        waiting.AddRange(queue);
      }

      HashSet<string> hashed = new(StringComparer.OrdinalIgnoreCase);
      int credited = 0;
      foreach (InventoryEntry entry in waiting)
      {
        foreach (string candidate in _windows.Candidates(entry.RelativePath))
        {
          if (!File.Exists(candidate))
          {
            continue;
          }

          FileInfo info = new(candidate);
          if (info.Length != entry.Size || !hashed.Add(candidate))
          {
            continue;
          }

          string hash;
          try
          {
            using (FileStream stream = File.OpenRead(candidate))
            {
              hash = _hasher.Hash(stream);
            }
          }
          catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
          {
            continue;
          }

          if (remaining.TryGetValue(hash, out Queue<InventoryEntry>? queue) && queue.Count > 0)
          {
            Note(hash);
            credited++;
          }
        }
      }

      return credited;
    }

    int CreditControlBackups()
    {
      List<InventoryEntry> waiting = [];
      foreach (Queue<InventoryEntry> queue in remaining.Values)
      {
        waiting.AddRange(queue);
      }

      int credited = 0;
      foreach (InventoryEntry entry in waiting)
      {
        string? candidate = _windows.ControlBackup(entry.RelativePath);
        if (candidate is null || !File.Exists(candidate))
        {
          continue;
        }

        if (Accept(entry))
        {
          credited++;
        }
      }

      return credited;
    }

    bool Accept(InventoryEntry entry)
    {
      if (!remaining.TryGetValue(entry.Sha256, out Queue<InventoryEntry>? queue))
      {
        return false;
      }

      int count = queue.Count;
      bool taken = false;
      for (int i = 0; i < count; i++)
      {
        InventoryEntry item = queue.Dequeue();
        if (!taken && item.RelativePath.Equals(entry.RelativePath, StringComparison.OrdinalIgnoreCase))
        {
          taken = true;
          found.Add(item);
          if (item.Required)
          {
            foundRequired++;
          }
        }
        else
        {
          queue.Enqueue(item);
        }
      }

      return taken;
    }

    void ReadSource(PendingSource source)
    {
      cancellationToken.ThrowIfCancellationRequested();
      int generation;
      lock (_memoryGate)
      {
        generation = _memoryGeneration;
      }

      List<ObservedFile> observed = [];
      lock (gate)
      {
        progress?.Report(new MatchProgress($"Opening {Label(source.Path)}", completed, -1, foundRequired));
      }

      _sources.ReadEach(source.Path, (file, stream) => _hasher.Hash(stream), (file, hash) =>
      {
        lock (gate)
        {
          observed.Add(new ObservedFile(file.RelativePath, hash));
          Note(hash);
          completed++;
          Report(file.RelativePath, force: false);
        }
      }, (file, notice) =>
      {
        cancellationToken.ThrowIfCancellationRequested();
        Report(file.RelativePath, force: notice == SourceReadNotice.Archive);
      }, cancellationToken);

      if (source.CanRemember)
      {
        Remember(source.Key, source.Stamp, observed, generation);
      }
    }

    void Replay(string sourcePath, IReadOnlyList<ObservedFile> files)
    {
      foreach (ObservedFile file in files)
      {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
          Note(file.Sha256);
        }
      }

      lock (gate)
      {
        progress?.Report(new MatchProgress($"Already checked {Label(sourcePath)}", completed, -1, foundRequired));
      }
    }

    void Note(string hash)
    {
      if (EmptyFiles.IsEmptyHash(hash) || CreatedFiles.IsCreatedHash(hash))
      {
        return;
      }

      if (!remaining.TryGetValue(hash, out Queue<InventoryEntry>? queue))
      {
        return;
      }

      while (queue.Count > 0)
      {
        InventoryEntry match = queue.Dequeue();
        found.Add(match);
        if (match.Required)
        {
          foundRequired++;
        }
      }
    }

    void Report(string detail, bool force)
    {
      lock (gate)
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

    static Exception Unwrap(AggregateException ex)
    {
      System.Collections.ObjectModel.ReadOnlyCollection<Exception> inner = ex.Flatten().InnerExceptions;
      foreach (Exception candidate in inner)
      {
        if (candidate is not OperationCanceledException)
        {
          return candidate;
        }
      }

      return inner.Count > 0 ? inner[0] : ex;
    }
  }

  private void DropRemovedSources(IReadOnlyList<string> sourcePaths)
  {
    HashSet<string> requested = new(StringComparer.OrdinalIgnoreCase);
    foreach (string sourcePath in sourcePaths)
    {
      requested.Add(Key(sourcePath));
    }

    lock (_memoryGate)
    {
      bool removed = false;
      foreach (string key in _memory.Keys)
      {
        if (!requested.Contains(key))
        {
          removed = true;
          break;
        }
      }

      if (removed)
      {
        _memory.Clear();
        _memoryGeneration++;
      }
    }
  }

  private bool TryRecall(string key, SourceStamp stamp, out IReadOnlyList<ObservedFile> files)
  {
    lock (_memoryGate)
    {
      if (_memory.TryGetValue(key, out SourceMemory? memory) && memory.Stamp == stamp)
      {
        files = memory.Files;
        return true;
      }
    }

    files = [];
    return false;
  }

  private void Remember(string key, SourceStamp stamp, List<ObservedFile> files, int generation)
  {
    lock (_memoryGate)
    {
      if (generation != _memoryGeneration)
      {
        return;
      }

      _memory[key] = new SourceMemory(stamp, files);
    }
  }

  private static bool TryStamp(string path, out SourceStamp stamp)
  {
    if (Directory.Exists(path))
    {
      long mix = 0;
      int count = 0;
      EnumerationOptions options = new()
      {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
      };
      foreach (string full in Directory.EnumerateFiles(path, "*", options))
      {
        FileInfo info = new(full);
        count++;
        mix = Mix(mix, Path.GetRelativePath(path, full), info.Length, info.LastWriteTimeUtc.Ticks);
      }

      stamp = new SourceStamp(mix, count);
      return true;
    }

    if (!File.Exists(path))
    {
      stamp = default;
      return false;
    }

    FileInfo file = new(path);
    stamp = new SourceStamp(Mix(0, file.Name, file.Length, file.LastWriteTimeUtc.Ticks), 1);
    return true;
  }

  private static long Mix(long mix, string name, long length, long ticks)
  {
    long value = length ^ ticks;
    foreach (char character in name)
    {
      value = unchecked((value * 131) + character);
    }

    return unchecked((mix * 397) ^ value);
  }

  private static string Key(string path)
  {
    string full = Path.GetFullPath(path);
    return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
  }

  private static string Label(string path)
  {
    string trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    string name = Path.GetFileName(trimmed);
    return name.Length == 0 ? path : name;
  }

  private sealed record SourceMemory(SourceStamp Stamp, IReadOnlyList<ObservedFile> Files);

  private readonly record struct ObservedFile(string RelativePath, string Sha256);

  private readonly record struct SourceStamp(long Mix, int Count);

  private readonly record struct PendingSource(string Path, string Key, SourceStamp Stamp, bool CanRemember);
}
