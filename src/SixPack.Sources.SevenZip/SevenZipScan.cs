using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using SixPack.Core.Sources;

namespace SixPack.Sources.SevenZip;

internal static class SevenZipScan
{
  private const int MaxArchiveDepth = 16;
  private const int MaxLeafFiles = 100_000;
  private const int SegmentBytes = 256 * 1024;
  private const int SegmentBudget = 512;
  private const long NestedBudgetBytes = 256L * 1024 * 1024;

  public static void Run<T>(string path, long inlineLimitBytes, Func<SourceFile, Stream, T> read, Action<SourceFile, T> collect, Action<SourceFile, SourceReadNotice>? starting, CancellationToken cancellationToken)
  {
    Scan<T> scan = new(inlineLimitBytes, read, collect, starting);
    scan.Execute(path, cancellationToken);
  }

  private sealed class Scan<T>
  {
    private readonly long _inlineLimitBytes;
    private readonly Func<SourceFile, Stream, T> _read;
    private readonly Action<SourceFile, T> _collect;
    private readonly Action<SourceFile, SourceReadNotice>? _starting;
    private readonly object _callbackLock = new();
    private readonly object _budgetLock = new();
    private readonly object _nestedLock = new();
    private readonly BlockingCollection<ArchiveWork> _archives = new();
    private readonly BlockingCollection<LeafWork> _leaves = new();
    private readonly List<Pipe> _pipes = [];
    private readonly ConcurrentBag<byte[]> _segments = new();
    private int _archivePending = 1;
    private int _leafPending = 1;
    private int _leafCount;
    private int _segmentCount;
    private long _nestedUsed;
    private bool _stop;
    private Exception? _error;

    public Scan(long inlineLimitBytes, Func<SourceFile, Stream, T> read, Action<SourceFile, T> collect, Action<SourceFile, SourceReadNotice>? starting)
    {
      _inlineLimitBytes = inlineLimitBytes;
      _read = read;
      _collect = collect;
      _starting = starting;
    }

    public void Execute(string path, CancellationToken cancellationToken)
    {
      ScratchSpace.SweepInactive();
      using (cancellationToken.Register(static state => ((Scan<T>)state!).Fail(new OperationCanceledException()), this))
      {
        int archiveWorkers = Math.Min(8, Environment.ProcessorCount);
        int hashWorkers = Math.Max(archiveWorkers + 1, Math.Min(Environment.ProcessorCount, archiveWorkers * 2));
        Task[] tasks = new Task[archiveWorkers + hashWorkers];
        for (int index = 0; index < archiveWorkers; index++)
        {
          tasks[index] = Task.Factory.StartNew(ArchiveLoop, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        for (int index = 0; index < hashWorkers; index++)
        {
          tasks[archiveWorkers + index] = Task.Factory.StartNew(HashLoop, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        try
        {
          EnqueueRoot(path);
        }
        catch (Exception ex)
        {
          Fail(ex);
        }
        finally
        {
          ReleaseArchive();
        }

        Task.WaitAll(tasks);
      }

      ScratchSpace.SweepInactive();
      _archives.Dispose();
      _leaves.Dispose();
      if (_error is not null)
      {
        ExceptionDispatchInfo.Capture(_error).Throw();
      }
    }

    private void EnqueueRoot(string path)
    {
      if (Directory.Exists(path))
      {
        AddArchive(new ArchiveWork
        {
          DiskPath = path,
          IsDirectory = true,
          Depth = 0,
          TopLevel = true,
        });
        return;
      }

      if (!File.Exists(path))
      {
        throw new InvalidOperationException($"Source was not found: {path}");
      }

      FileInfo info = new(path);
      bool expand = ArchivePaths.LooksLikeMicrosoftExpand(path);
      InstallShieldKind shield = expand ? InstallShieldKind.None : InstallShieldOf(path);
      if (expand || shield != InstallShieldKind.None || ArchivePaths.IsArchiveExtension(path) || (ArchivePaths.IsExe(path) && ArchivePaths.LooksLikeIExpress(path)))
      {
        AddArchive(new ArchiveWork
        {
          DiskPath = path,
          Depth = 0,
          TopLevel = true,
          Size = info.Length,
          Formats = expand ? new[] { ArchiveFormats.MsLz } : null,
          InstallShield = shield,
        });
        return;
      }

      SubmitDisk(new SourceFile(Path.GetFileName(path), info.Length), path, null);
    }

    private void ArchiveLoop()
    {
      foreach (ArchiveWork work in _archives.GetConsumingEnumerable())
      {
        try
        {
          if (_error is null)
          {
            if (work.IsDirectory)
            {
              ReadDirectory(work);
            }
            else
            {
              ReadArchive(work);
            }
          }
        }
        catch (Exception ex)
        {
          Fail(ex);
        }
        finally
        {
          work.Dispose();
          ReleaseArchive();
        }
      }
    }

    private void HashLoop()
    {
      foreach (LeafWork work in _leaves.GetConsumingEnumerable())
      {
        Stream? opened = null;
        try
        {
          if (_error is null)
          {
            opened = work.Stream ?? OpenDisk(work.DiskPath!);
            T value = _read(work.File, opened);
            lock (_callbackLock)
            {
              _collect(work.File, value);
            }
          }
        }
        catch (Exception ex)
        {
          Fail(ex);
        }
        finally
        {
          try
          {
            if (work.Stream is null)
            {
              opened?.Dispose();
            }

            work.Cleanup?.Invoke();
          }
          catch (Exception ex)
          {
            Fail(ex);
          }

          ReleaseLeaf();
        }
      }
    }

    private void ReadDirectory(ArchiveWork work)
    {
      EnumerationOptions options = new()
      {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
      };
      string root = Path.GetFullPath(work.DiskPath!);
      List<DiskCab> chained = [];
      foreach (string full in Directory.EnumerateFiles(root, "*", options))
      {
        if (_error is not null)
        {
          return;
        }

        string relative = Path.GetRelativePath(root, full).Replace('\\', '/');
        if (work.Prefix.Length > 0)
        {
          relative = work.Prefix + "/" + relative;
        }

        FileInfo info = new(full);
        SourceFile file = new(relative, info.Length);
        bool expand = ArchivePaths.LooksLikeMicrosoftExpand(full);
        InstallShieldKind shield = expand ? InstallShieldKind.None : InstallShieldOf(full);
        bool archive = work.Depth < MaxArchiveDepth && (expand || shield != InstallShieldKind.None || ArchivePaths.IsArchiveExtension(full) || (ArchivePaths.IsExe(full) && ArchivePaths.LooksLikeIExpress(full)));
        if (archive && CabLinkReader.TryReadFile(full, out CabLink link) && link.IsChained)
        {
          SubmitDisk(file, full, null);
          chained.Add(new DiskCab(full, relative, info.Length, link));
        }
        else if (archive)
        {
          SubmitDisk(file, full, null);
          AddArchive(new ArchiveWork
          {
            DiskPath = full,
            Prefix = relative,
            Depth = work.Depth,
            Notify = true,
            Size = info.Length,
            ContainerHashed = true,
            Formats = expand ? new[] { ArchiveFormats.MsLz } : null,
            InstallShield = shield,
          });
        }
        else
        {
          SubmitDisk(file, full, null);
        }
      }

      OpenDiskCabinetSets(chained, work.Depth);
    }

    private readonly record struct DiskCab(string FullPath, string Relative, long Size, CabLink Link);

    private void OpenDiskCabinetSets(List<DiskCab> cabs, int depth)
    {
      if (cabs.Count == 0)
      {
        return;
      }

      Dictionary<string, DiskCab> byName = new(StringComparer.OrdinalIgnoreCase);
      foreach (DiskCab cab in cabs)
      {
        byName[Path.GetFileName(cab.FullPath)] = cab;
      }

      HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
      foreach (DiskCab cab in cabs)
      {
        string name = Path.GetFileName(cab.FullPath);
        if (seen.Contains(name))
        {
          continue;
        }

        if (cab.Link.Previous.Length > 0 && byName.ContainsKey(Path.GetFileName(cab.Link.Previous)))
        {
          continue;
        }

        List<DiskCab> chain = [];
        DiskCab cursor = cab;
        while (seen.Add(Path.GetFileName(cursor.FullPath)))
        {
          chain.Add(cursor);
          if (cursor.Link.Next.Length == 0 || !byName.TryGetValue(Path.GetFileName(cursor.Link.Next), out DiskCab next))
          {
            break;
          }

          cursor = next;
        }

        DiskCab head = chain[0];
        AddArchive(new ArchiveWork
        {
          DiskPath = head.FullPath,
          Prefix = head.Relative,
          Depth = depth,
          Notify = true,
          Size = head.Size,
          ContainerHashed = true,
          FollowCabinets = chain.Count > 1,
          Formats = chain.Count > 1 ? [ArchiveFormats.Cab] : null,
        });
      }

      foreach (DiskCab cab in cabs)
      {
        if (seen.Contains(Path.GetFileName(cab.FullPath)))
        {
          continue;
        }

        AddArchive(new ArchiveWork
        {
          DiskPath = cab.FullPath,
          Prefix = cab.Relative,
          Depth = depth,
          Notify = true,
          Size = cab.Size,
          ContainerHashed = true,
        });
      }
    }

    private void ReadArchive(ArchiveWork work)
    {
      AttachCabinetNeighbors(work);
      string display = work.Prefix.Length > 0 ? work.Prefix : Path.GetFileName(work.DiskPath ?? "");
      if (work.Notify)
      {
        Notice(new SourceFile(display, work.Size), SourceReadNotice.Archive);
      }

      if (work.InstallShield != InstallShieldKind.None)
      {
        ExpandInstallShield(work, display);
        return;
      }

      bool exe = IsExeWork(work);
      if (exe && !IsSelfExtractor(work))
      {
        SubmitOwned(work, display);
        return;
      }

      ArchiveSession? session = null;
      try
      {
        session = OpenWork(work, display);
        if (exe)
        {
          ExpandCabinet(work, session, display);
        }
        else
        {
          ExpandEntries(work, session, display);
        }
      }
      catch (ArchiveOpenException)
      {
        session?.Dispose();
        session = null;
        if (work.TopLevel && !exe)
        {
          throw new InvalidOperationException($"Could not open {Path.GetFileName(work.DiskPath ?? display)}.");
        }

        if (work.ContainerHashed)
        {
          return;
        }

        SubmitOwned(work, display);
      }
      finally
      {
        session?.Dispose();
      }
    }

    private static InstallShieldKind InstallShieldOf(string path)
    {
      if (ArchivePaths.LooksLikeInstallShieldZ(path))
      {
        return InstallShieldKind.Z;
      }

      if (ArchivePaths.LooksLikeInstallShieldInstaller(path))
      {
        return InstallShieldKind.Installer;
      }

      return InstallShieldKind.None;
    }

    private void ExpandInstallShield(ArchiveWork work, string display)
    {
      Stream stream = work.OwnedStream ?? OpenDisk(work.DiskPath!);
      bool close = work.OwnedStream is null;
      try
      {
        stream.Position = 0;
        IReadOnlyList<InstallShieldMember> members = InstallShieldArchive.Read(stream, work.InstallShield);
        List<ArchiveWork> parked = [];
        try
        {
          foreach (InstallShieldMember member in members)
          {
            ThrowIfStopped();
            byte[] payload = InstallShieldArchive.ReadBytes(stream, member);
            string relative = display.Length == 0 ? member.Name : display + "/" + member.Name;
            SourceFile file = new(relative, payload.Length);
            if (work.Depth + 1 < MaxArchiveDepth && (ArchivePaths.IsArchiveExtension(member.Name) || ArchivePaths.IsExe(member.Name) || ArchivePaths.IsExpandName(member.Name) || ArchivePaths.IsZName(member.Name)))
            {
              Capture capture = Capture.Create(this, payload.Length, ArchivePaths.NestedFileName(member.Name));
              try
              {
                capture.Write(payload);
                capture.CommitArchive(this, file, work.Depth + 1, parked);
              }
              finally
              {
                capture.Abort();
              }

              continue;
            }

            Pipe pipe = CreatePipe();
            try
            {
              Notice(file, SourceReadNotice.File);
              Submit(new LeafWork
              {
                File = file,
                Stream = pipe.Reader,
                Cleanup = () => pipe.Reader.Dispose(),
              });
              pipe.Write(payload);
              pipe.Complete();
            }
            catch
            {
              pipe.Cancel();
              throw;
            }
          }

          OpenParkedCabinets(parked);
        }
        finally
        {
          foreach (ArchiveWork leftover in parked)
          {
            leftover.Dispose();
          }
        }
      }
      finally
      {
        if (close)
        {
          stream.Dispose();
        }
      }
    }

    private static bool HasSignature(ArchiveWork work, ReadOnlySpan<byte> signature)
    {
      if (work.OwnedStream is not null)
      {
        return ArchivePaths.HasSignature(work.OwnedStream, signature);
      }

      if (work.DiskPath is null)
      {
        return false;
      }

      try
      {
        using (FileStream stream = File.OpenRead(work.DiskPath))
        {
          return ArchivePaths.HasSignature(stream, signature);
        }
      }
      catch (IOException)
      {
        return false;
      }
      catch (UnauthorizedAccessException)
      {
        return false;
      }
    }

    private static bool HasSzdd(ArchiveWork work)
    {
      if (work.OwnedStream is not null)
      {
        return ArchivePaths.HasSzddSignature(work.OwnedStream);
      }

      if (work.DiskPath is null)
      {
        return false;
      }

      try
      {
        using (FileStream stream = File.OpenRead(work.DiskPath))
        {
          return ArchivePaths.HasSzddSignature(stream);
        }
      }
      catch (IOException)
      {
        return false;
      }
      catch (UnauthorizedAccessException)
      {
        return false;
      }
    }

    private static bool CapturedExtractor(ArchiveWork work)
    {
      if (work.OwnedStream is not null)
      {
        return ArchivePaths.HasExtractOpt(work.OwnedStream);
      }

      return work.DiskPath is not null && ArchivePaths.LooksLikeIExpress(work.DiskPath);
    }

    private static bool IsExeWork(ArchiveWork work)
    {
      if (work.Formats is not null)
      {
        bool cab = false;
        bool pe = false;
        foreach (Guid format in work.Formats)
        {
          if (format == ArchiveFormats.Cab)
          {
            cab = true;
          }

          if (format == ArchiveFormats.Pe)
          {
            pe = true;
          }
        }

        return pe && !cab;
      }

      return ArchivePaths.IsExe(work.DiskPath ?? work.Prefix);
    }

    private void ExpandEntries(ArchiveWork work, ArchiveSession session, string display)
    {
      bool skipTables = ArchivePaths.IsInstaller(work.DiskPath ?? work.Prefix);
      uint count = session.Count;
      List<uint> indices = [];
      Dictionary<uint, ArchiveItem> items = [];
      for (uint index = 0; index < count; index++)
      {
        ArchiveItem item = session.GetItem(index);
        if (item.IsFolder)
        {
          continue;
        }

        if (item.IsEncrypted)
        {
          throw new InvalidOperationException("This archive is encrypted. SixPack cannot read it.");
        }

        string name = ArchivePaths.Normalize(item.Name);
        if (skipTables && name.StartsWith('!'))
        {
          continue;
        }

        indices.Add(index);
        items.Add(index, item with { Name = name });
      }

      if (indices.Count == 0)
      {
        return;
      }

      indices.Sort();
      SinkState sink = new();
      List<ArchiveWork> parked = [];
      try
      {
        session.Extract(indices.ToArray(), (index, _) =>
        {
          sink.Commit();
          ThrowIfStopped();
          ArchiveItem item = items[index];
          string relative = display.Length == 0 ? item.Name : display + "/" + item.Name;
          OpenSink opened = OpenSinkFor(work, new SourceFile(relative, item.Size), item, parked);
          sink.Arm(opened);
          return opened.Stream;
        }, (_, _) => sink.Commit());
        sink.Commit();
        OpenParkedCabinets(parked);
        parked.Clear();
      }
      finally
      {
        foreach (ArchiveWork pending in parked)
        {
          pending.Dispose();
        }

        sink.Abort();
      }
    }

    private void ExpandCabinet(ArchiveWork work, ArchiveSession session, string display)
    {
      uint count = session.Count;
      uint? cabinet = null;
      long cabinetSize = 0;
      string cabinetName = "";
      for (uint index = 0; index < count; index++)
      {
        ArchiveItem candidate = session.GetItem(index);
        if (candidate.IsFolder)
        {
          continue;
        }

        string name = ArchivePaths.Normalize(candidate.Name);
        if (!name.EndsWith("RCDATA/CABINET", StringComparison.OrdinalIgnoreCase))
        {
          continue;
        }

        cabinetName = name;

        if (candidate.IsEncrypted)
        {
          throw new InvalidOperationException("This archive is encrypted. SixPack cannot read it.");
        }

        cabinet = index;
        cabinetSize = candidate.Size;
        break;
      }

      if (cabinet is null)
      {
        session.Dispose();
        if (!work.ContainerHashed)
        {
          SubmitOwned(work, display);
        }

        return;
      }

      SinkState sink = new();
      try
      {
        Capture capture = Capture.Create(this, cabinetSize, "nested.cab");
        OpenSink opened = new(new StreamOut(capture), () => capture.CommitCabinet(this, work, display, cabinetName, cabinetSize), capture.Abort);
        session.Extract([cabinet.Value], (_, _) =>
        {
          sink.Commit();
          ThrowIfStopped();
          sink.Arm(opened);
          return opened.Stream;
        }, (_, _) => sink.Commit());
        sink.Commit();
      }
      finally
      {
        sink.Abort();
      }
    }

    private OpenSink OpenSinkFor(ArchiveWork work, SourceFile file, ArchiveItem item, List<ArchiveWork> parked)
    {
      if (work.Depth + 1 < MaxArchiveDepth && (ArchivePaths.IsArchiveExtension(item.Name) || ArchivePaths.IsExe(item.Name) || ArchivePaths.IsExpandName(item.Name) || ArchivePaths.IsZName(item.Name)))
      {
        Capture capture = Capture.Create(this, item.Size, ArchivePaths.NestedFileName(item.Name));
        return new OpenSink(new StreamOut(capture), () => capture.CommitArchive(this, file, work.Depth + 1, parked), capture.Abort);
      }

      Pipe pipe = CreatePipe();
      try
      {
        Notice(file, SourceReadNotice.File);
        Submit(new LeafWork
        {
          File = file,
          Stream = pipe.Reader,
          Cleanup = () => pipe.Reader.Dispose(),
        });
      }
      catch
      {
        pipe.Cancel();
        throw;
      }

      return new OpenSink(new PipeOut(pipe), pipe.Complete, pipe.Cancel);
    }

    private ArchiveSession OpenWork(ArchiveWork work, string display)
    {
      Guid[] formats = work.Formats ?? FormatsFor(work);
      CabVolumeCallback? volumes = null;
      if (work.FollowCabinets && work.DiskPath is not null)
      {
        string? directory = Path.GetDirectoryName(work.DiskPath);
        if (!string.IsNullOrEmpty(directory))
        {
          volumes = new CabVolumeCallback(directory);
        }
      }

      if (work.OwnedStream is not null)
      {
        work.OwnedStream.Position = 0;
        return ArchiveSession.Open(work.OwnedStream, formats, display, leaveOpen: true, volumes);
      }

      if (work.Formats is not null || volumes is not null)
      {
        FileStream stream = OpenDisk(work.DiskPath!);
        try
        {
          return ArchiveSession.Open(stream, formats, display, leaveOpen: false, volumes);
        }
        catch
        {
          stream.Dispose();
          throw;
        }
      }

      return ArchiveSession.Open(work.DiskPath!);
    }

    private static void AttachCabinetNeighbors(ArchiveWork work)
    {
      if (work.FollowCabinets || work.IsDirectory || work.DiskPath is null)
      {
        return;
      }

      bool cabinet = Path.GetExtension(work.DiskPath).Equals(".cab", StringComparison.OrdinalIgnoreCase);
      if (!cabinet && work.Formats is not null)
      {
        foreach (Guid format in work.Formats)
        {
          if (format == ArchiveFormats.Cab)
          {
            cabinet = true;
          }
        }
      }

      if (!cabinet || !CabLinkReader.TryReadFile(work.DiskPath, out CabLink link) || !link.IsChained)
      {
        return;
      }

      string? directory = Path.GetDirectoryName(work.DiskPath);
      if (string.IsNullOrEmpty(directory))
      {
        return;
      }

      if (File.Exists(Path.Combine(directory, Path.GetFileName(link.Next))) || File.Exists(Path.Combine(directory, Path.GetFileName(link.Previous))))
      {
        work.FollowCabinets = true;
        work.Formats ??= [ArchiveFormats.Cab];
      }
    }

    private void OpenParkedCabinets(List<ArchiveWork> parked)
    {
      if (parked.Count == 0)
      {
        return;
      }

      List<ArchiveWork> mine = [.. parked];
      parked.Clear();
      HashSet<ArchiveWork> owned = [.. mine];
      try
      {
        Dictionary<string, ArchiveWork> byName = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<ArchiveWork, CabLink> links = [];
        foreach (ArchiveWork work in mine)
        {
          if (!owned.Contains(work))
          {
            continue;
          }

          if (!TryReadParkedLink(work, out CabLink link))
          {
            owned.Remove(work);
            AddArchive(work);
            continue;
          }

          byName[Path.GetFileName(work.Prefix)] = work;
          links[work] = link;
        }

        HashSet<ArchiveWork> seen = [];
        foreach (ArchiveWork work in links.Keys)
        {
          if (!owned.Contains(work) || seen.Contains(work))
          {
            continue;
          }

          CabLink link = links[work];
          if (link.Previous.Length > 0 && byName.ContainsKey(Path.GetFileName(link.Previous)))
          {
            continue;
          }

          List<ArchiveWork> chain = [];
          ArchiveWork cursor = work;
          while (owned.Contains(cursor) && seen.Add(cursor))
          {
            chain.Add(cursor);
            CabLink cursorLink = links[cursor];
            if (cursorLink.Next.Length == 0 || !byName.TryGetValue(Path.GetFileName(cursorLink.Next), out ArchiveWork? next))
            {
              break;
            }

            cursor = next;
          }

          if (chain.Count == 1)
          {
            owned.Remove(chain[0]);
            AddArchive(chain[0]);
            continue;
          }

          string setDirectory = ScratchSpace.Create();
          try
          {
            foreach (ArchiveWork part in chain)
            {
              string destination = Path.Combine(setDirectory, Path.GetFileName(part.Prefix));
              CopyCabinet(part, destination);
              owned.Remove(part);
              part.Dispose();
            }

            ArchiveWork head = chain[0];
            AddArchive(new ArchiveWork
            {
              DiskPath = Path.Combine(setDirectory, Path.GetFileName(head.Prefix)),
              Prefix = head.Prefix,
              Depth = head.Depth,
              Notify = true,
              Size = head.Size,
              ContainerHashed = true,
              FollowCabinets = true,
              Formats = [ArchiveFormats.Cab],
              TempDirectory = setDirectory,
            });
          }
          catch
          {
            ScratchSpace.Delete(setDirectory);
            throw;
          }
        }

        foreach (ArchiveWork work in owned)
        {
          AddArchive(work);
        }

        owned.Clear();
      }
      catch
      {
        foreach (ArchiveWork work in owned)
        {
          work.Dispose();
        }

        throw;
      }
    }

    private static bool TryReadParkedLink(ArchiveWork work, out CabLink link)
    {
      link = default;
      if (work.OwnedStream is not null)
      {
        return CabLinkReader.TryRead(work.OwnedStream, out link) && link.IsChained;
      }

      if (work.DiskPath is null)
      {
        return false;
      }

      return CabLinkReader.TryReadFile(work.DiskPath, out link) && link.IsChained;
    }

    private static void CopyCabinet(ArchiveWork work, string destination)
    {
      if (work.OwnedStream is not null)
      {
        work.OwnedStream.Position = 0;
        using (FileStream file = new(destination, FileMode.Create, FileAccess.Write, FileShare.Read))
        {
          work.OwnedStream.CopyTo(file);
        }

        return;
      }

      File.Copy(work.DiskPath!, destination, overwrite: true);
    }

    private bool IsSelfExtractor(ArchiveWork work)
    {
      if (work.OwnedStream is not null)
      {
        return ArchivePaths.HasExtractOpt(work.OwnedStream);
      }

      return work.DiskPath is not null && ArchivePaths.LooksLikeIExpress(work.DiskPath);
    }

    private void SubmitOwned(ArchiveWork work, string relative)
    {
      SourceFile file = new(relative, work.Size);
      if (work.OwnedStream is not null)
      {
        Stream stream = work.OwnedStream;
        work.OwnedStream = null;
        stream.Position = 0;
        long reserved = work.ReservedBytes;
        work.ReservedBytes = 0;
        string? temp = work.TempDirectory;
        work.TempDirectory = null;
        Notice(file, SourceReadNotice.File);
        Submit(new LeafWork
        {
          File = file,
          Stream = stream,
          Cleanup = () =>
          {
            stream.Dispose();
            ReleaseNested(reserved);
            if (temp is not null)
            {
              ScratchSpace.Delete(temp);
            }
          },
        });
        return;
      }

      string? directory = work.TempDirectory;
      work.TempDirectory = null;
      SubmitDisk(file, work.DiskPath!, directory is null ? null : () => ScratchSpace.Delete(directory));
    }

    private void SubmitDisk(SourceFile file, string diskPath, Action? cleanup)
    {
      Notice(file, SourceReadNotice.File);
      Submit(new LeafWork
      {
        File = file,
        DiskPath = diskPath,
        Cleanup = cleanup,
      });
    }

    private void Submit(LeafWork work)
    {
      int count = Interlocked.Increment(ref _leafCount);
      if (count > MaxLeafFiles)
      {
        throw new InvalidOperationException($"This source expanded into more than {MaxLeafFiles:N0} files, so SixPack stopped.");
      }

      Interlocked.Increment(ref _leafPending);
      try
      {
        _leaves.Add(work);
      }
      catch (InvalidOperationException)
      {
        Interlocked.Decrement(ref _leafPending);
        work.Cleanup?.Invoke();
        throw new OperationCanceledException();
      }
    }

    private void AddArchive(ArchiveWork work)
    {
      Interlocked.Increment(ref _archivePending);
      try
      {
        _archives.Add(work);
      }
      catch (InvalidOperationException)
      {
        Interlocked.Decrement(ref _archivePending);
        work.Dispose();
      }
    }

    private void ReleaseArchive()
    {
      if (Interlocked.Decrement(ref _archivePending) == 0)
      {
        Complete(_archives);
        ReleaseLeaf();
      }
    }

    private void ReleaseLeaf()
    {
      if (Interlocked.Decrement(ref _leafPending) == 0)
      {
        Complete(_leaves);
      }
    }

    private void Notice(SourceFile file, SourceReadNotice notice)
    {
      if (_starting is null)
      {
        return;
      }

      lock (_callbackLock)
      {
        _starting(file, notice);
      }
    }

    private void CollectStream(SourceFile file, Stream stream)
    {
      int count = Interlocked.Increment(ref _leafCount);
      if (count > MaxLeafFiles)
      {
        throw new InvalidOperationException($"This source expanded into more than {MaxLeafFiles:N0} files, so SixPack stopped.");
      }

      Notice(file, SourceReadNotice.File);
      T value = _read(file, stream);
      lock (_callbackLock)
      {
        _collect(file, value);
      }
    }

    private void ThrowIfStopped()
    {
      if (_error is not null || Volatile.Read(ref _stop))
      {
        throw new OperationCanceledException();
      }
    }

    public void Fail(Exception ex)
    {
      if (Interlocked.CompareExchange(ref _error, ex, null) is not null)
      {
        return;
      }

      Volatile.Write(ref _stop, true);
      lock (_budgetLock)
      {
        Monitor.PulseAll(_budgetLock);
      }

      Pipe[] pipes;
      lock (_pipes)
      {
        pipes = _pipes.ToArray();
      }

      foreach (Pipe pipe in pipes)
      {
        pipe.Cancel();
      }

      Complete(_archives);
      Complete(_leaves);
    }

    public bool TryReserve(long size)
    {
      if (size <= 0 || size > _inlineLimitBytes)
      {
        return false;
      }

      lock (_nestedLock)
      {
        if (_nestedUsed + size > NestedBudgetBytes)
        {
          return false;
        }

        _nestedUsed += size;
        return true;
      }
    }

    public void ReleaseNested(long size)
    {
      if (size <= 0)
      {
        return;
      }

      lock (_nestedLock)
      {
        _nestedUsed -= size;
      }
    }

    private Pipe CreatePipe()
    {
      Pipe pipe = new(this);
      lock (_pipes)
      {
        _pipes.Add(pipe);
      }

      return pipe;
    }

    private byte[] RentSegment(Pipe pipe)
    {
      while (true)
      {
        if (Volatile.Read(ref _stop) || pipe.IsCanceled)
        {
          throw new OperationCanceledException();
        }

        bool overdraft = !pipe.HasQueued;
        lock (_budgetLock)
        {
          if (Volatile.Read(ref _stop))
          {
            throw new OperationCanceledException();
          }

          if (_segmentCount < SegmentBudget || overdraft)
          {
            _segmentCount++;
            break;
          }

          Monitor.Wait(_budgetLock);
        }
      }

      if (_segments.TryTake(out byte[]? buffer))
      {
        return buffer;
      }

      return new byte[SegmentBytes];
    }

    private void ReturnSegment(byte[] buffer)
    {
      _segments.Add(buffer);
      lock (_budgetLock)
      {
        _segmentCount--;
        Monitor.PulseAll(_budgetLock);
      }
    }

    private static Guid[] FormatsFor(ArchiveWork work)
    {
      if (work.DiskPath is not null && work.Formats is null)
      {
        return ArchiveFormats.ForPath(work.DiskPath);
      }

      return work.Formats ?? ArchiveFormats.ForExtension(Path.GetExtension(work.Prefix));
    }

    private static FileStream OpenDisk(string path)
    {
      return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, SegmentBytes, FileOptions.SequentialScan);
    }

    private static void Complete<TItem>(BlockingCollection<TItem> queue)
    {
      try
      {
        queue.CompleteAdding();
      }
      catch (InvalidOperationException)
      {
      }
    }

    private sealed class ArchiveWork : IDisposable
    {
      public string? DiskPath { get; set; }

      public Stream? OwnedStream { get; set; }

      public string? TempDirectory { get; set; }

      public string Prefix { get; set; } = "";

      public int Depth { get; set; }

      public bool TopLevel { get; set; }

      public bool ContainerHashed { get; set; }

      public bool FollowCabinets { get; set; }

      public bool Notify { get; set; }

      public bool IsDirectory { get; set; }

      public long Size { get; set; }

      public long ReservedBytes { get; set; }

      public Guid[]? Formats { get; set; }

      public InstallShieldKind InstallShield { get; set; }

      public Action<long>? ReleaseReserved { get; set; }

      public void Dispose()
      {
        OwnedStream?.Dispose();
        OwnedStream = null;
        if (TempDirectory is not null)
        {
          ScratchSpace.Delete(TempDirectory);
          TempDirectory = null;
        }

        long reserved = ReservedBytes;
        ReservedBytes = 0;
        ReleaseReserved?.Invoke(reserved);
      }
    }

    private sealed class LeafWork
    {
      public SourceFile File { get; set; } = new("", 0);

      public Stream? Stream { get; set; }

      public string? DiskPath { get; set; }

      public Action? Cleanup { get; set; }
    }

    private readonly record struct Chunk(byte[] Buffer, int Count);

    private sealed class Pipe
    {
      private readonly Scan<T> _scan;
      private readonly object _gate = new();
      private readonly Queue<Chunk> _pending = new();
      private byte[]? _tail;
      private int _tailUsed;
      private bool _completed;
      private bool _canceled;

      public Pipe(Scan<T> scan)
      {
        _scan = scan;
        Reader = new PipeReader(this);
      }

      public PipeReader Reader { get; }

      public bool IsCanceled
      {
        get
        {
          lock (_gate)
          {
            return _canceled;
          }
        }
      }

      public bool HasQueued
      {
        get
        {
          lock (_gate)
          {
            return _pending.Count > 0;
          }
        }
      }

      public void Write(ReadOnlySpan<byte> data)
      {
        while (data.Length > 0)
        {
          EnsureTail();
          int room = SegmentBytes - _tailUsed;
          int take = Math.Min(room, data.Length);
          data.Slice(0, take).CopyTo(_tail.AsSpan(_tailUsed));
          _tailUsed += take;
          data = data.Slice(take);
          if (_tailUsed == SegmentBytes)
          {
            PublishTail();
          }
        }
      }

      public void Complete()
      {
        byte[]? extra = null;
        lock (_gate)
        {
          if (_canceled || _completed)
          {
            return;
          }

          if (_tail is not null && _tailUsed > 0)
          {
            _pending.Enqueue(new Chunk(_tail, _tailUsed));
          }
          else
          {
            extra = _tail;
          }

          _tail = null;
          _tailUsed = 0;
          _completed = true;
          Monitor.PulseAll(_gate);
        }

        if (extra is not null)
        {
          _scan.ReturnSegment(extra);
        }
      }

      public void Cancel()
      {
        List<byte[]> released = [];
        lock (_gate)
        {
          if (_canceled)
          {
            return;
          }

          _canceled = true;
          if (_tail is not null)
          {
            released.Add(_tail);
            _tail = null;
            _tailUsed = 0;
          }

          while (_pending.Count > 0)
          {
            released.Add(_pending.Dequeue().Buffer);
          }

          Monitor.PulseAll(_gate);
        }

        foreach (byte[] buffer in released)
        {
          _scan.ReturnSegment(buffer);
        }
      }

      public int Read(Span<byte> destination, ref byte[]? current, ref int offset, ref int count)
      {
        int filled = 0;
        while (filled < destination.Length)
        {
          byte[] chunk;
          int chunkOffset;
          lock (_gate)
          {
            while (count == 0 && _pending.Count == 0 && !_completed && !_canceled)
            {
              Monitor.Wait(_gate);
            }

            if (count == 0 && _pending.Count == 0)
            {
              if (_completed)
              {
                return filled;
              }

              throw new OperationCanceledException();
            }

            if (count == 0)
            {
              Chunk next = _pending.Dequeue();
              current = next.Buffer;
              count = next.Count;
              offset = 0;
            }

            chunk = current!;
            chunkOffset = offset;
          }

          int copy = Math.Min(destination.Length - filled, count - chunkOffset);
          chunk.AsSpan(chunkOffset, copy).CopyTo(destination.Slice(filled));
          filled += copy;
          offset = chunkOffset + copy;
          if (offset == count)
          {
            current = null;
            count = 0;
            offset = 0;
            _scan.ReturnSegment(chunk);
          }
        }

        return filled;
      }

      private void EnsureTail()
      {
        if (_tail is not null && _tailUsed < SegmentBytes)
        {
          return;
        }

        byte[] rented = _scan.RentSegment(this);
        lock (_gate)
        {
          if (!_canceled && !_completed)
          {
            _tail = rented;
            _tailUsed = 0;
            return;
          }
        }

        _scan.ReturnSegment(rented);
        throw new OperationCanceledException();
      }

      private void PublishTail()
      {
        byte[]? abandon = null;
        lock (_gate)
        {
          if (_canceled || _completed)
          {
            abandon = _tail;
            _tail = null;
            _tailUsed = 0;
          }
          else if (_tail is not null)
          {
            _pending.Enqueue(new Chunk(_tail, _tailUsed));
            _tail = null;
            _tailUsed = 0;
            Monitor.PulseAll(_gate);
          }
        }

        if (abandon is not null)
        {
          _scan.ReturnSegment(abandon);
          throw new OperationCanceledException();
        }
      }
    }

    private sealed class PipeReader : Stream
    {
      private readonly Pipe _pipe;
      private byte[]? _current;
      private int _offset;
      private int _count;

      public PipeReader(Pipe pipe)
      {
        _pipe = pipe;
      }

      public override bool CanRead => true;

      public override bool CanSeek => false;

      public override bool CanWrite => false;

      public override long Length => throw new NotSupportedException();

      public override long Position
      {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
      }

      public override void Flush()
      {
      }

      public override int Read(byte[] buffer, int offset, int count)
      {
        return Read(buffer.AsSpan(offset, count));
      }

      public override int Read(Span<byte> buffer)
      {
        return _pipe.Read(buffer, ref _current, ref _offset, ref _count);
      }

      public override long Seek(long offset, SeekOrigin origin)
      {
        throw new NotSupportedException();
      }

      public override void SetLength(long value)
      {
        throw new NotSupportedException();
      }

      public override void Write(byte[] buffer, int offset, int count)
      {
        throw new NotSupportedException();
      }

      protected override void Dispose(bool disposing)
      {
        if (disposing)
        {
          _pipe.Cancel();
        }

        base.Dispose(disposing);
      }
    }

    private sealed class PipeOut : ISequentialOutStream
    {
      private readonly Pipe _pipe;

      public PipeOut(Pipe pipe)
      {
        _pipe = pipe;
      }

      public unsafe int Write(IntPtr data, uint size, IntPtr processedSize)
      {
        try
        {
          if (size > 0)
          {
            _pipe.Write(new ReadOnlySpan<byte>((void*)data, (int)size));
          }

          if (processedSize != IntPtr.Zero)
          {
            Marshal.WriteInt32(processedSize, (int)size);
          }

          return 0;
        }
        catch (OperationCanceledException)
        {
          return ExtractCallback.Abort;
        }
      }
    }

    private sealed class Capture : Stream
    {
      private readonly Scan<T> _scan;
      private Stream? _inner;
      private string? _tempDirectory;
      private string? _diskPath;
      private long _reserved;
      private bool _settled;

      private Capture(Scan<T> scan, Stream inner, string? tempDirectory, string? diskPath, long reserved)
      {
        _scan = scan;
        _inner = inner;
        _tempDirectory = tempDirectory;
        _diskPath = diskPath;
        _reserved = reserved;
      }

      public static Capture Create(Scan<T> scan, long size, string fileName)
      {
        if (scan.TryReserve(size))
        {
          try
          {
            int capacity = size > int.MaxValue ? 0 : (int)size;
            return new Capture(scan, new MemoryStream(capacity), null, null, size);
          }
          catch (OutOfMemoryException)
          {
            scan.ReleaseNested(size);
          }
        }

        string directory = ScratchSpace.Create();
        string disk = Path.Combine(directory, fileName);
        FileStream file = new(disk, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, SegmentBytes, FileOptions.SequentialScan);
        return new Capture(scan, file, directory, disk, 0);
      }

      public void CommitArchive(Scan<T> scan, SourceFile file, int depth, List<ArchiveWork> parked)
      {
        HashContainer(scan, file);
        ArchiveWork nested = new()
        {
          Prefix = file.RelativePath,
          Depth = depth,
          Notify = true,
          Size = file.Size,
          ContainerHashed = true,
          Formats = ArchiveFormats.ForExtension(Path.GetExtension(file.RelativePath)),
          ReleaseReserved = scan.ReleaseNested,
        };
        HandOff(nested);
        if (ArchivePaths.IsExe(file.RelativePath) && !CapturedExtractor(nested))
        {
          nested.Dispose();
          return;
        }

        if (ArchivePaths.IsExpandName(file.RelativePath))
        {
          if (HasSzdd(nested))
          {
            nested.Formats = new[] { ArchiveFormats.MsLz };
          }
          else if (HasSignature(nested, InstallShieldSignatures.Installer))
          {
            nested.InstallShield = InstallShieldKind.Installer;
          }
          else
          {
            nested.Dispose();
            return;
          }
        }
        else if (ArchivePaths.IsZName(file.RelativePath))
        {
          if (!HasSignature(nested, InstallShieldSignatures.Z))
          {
            nested.Dispose();
            return;
          }

          nested.InstallShield = InstallShieldKind.Z;
        }

        if (TryReadParkedLink(nested, out _))
        {
          parked.Add(nested);
          return;
        }

        scan.AddArchive(nested);
      }

      private void HashContainer(Scan<T> scan, SourceFile file)
      {
        if (_inner is null)
        {
          return;
        }

        _inner.Flush();
        using (Stream copy = CopyContainer())
        {
          scan.CollectStream(file, copy);
        }

        if (_inner is MemoryStream memory)
        {
          memory.Position = 0;
        }
      }

      private Stream CopyContainer()
      {
        if (_inner is MemoryStream memory)
        {
          return new MemoryStream(memory.ToArray(), writable: false);
        }

        return new FileStream(_diskPath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, SegmentBytes, FileOptions.SequentialScan);
      }

      public void CommitCabinet(Scan<T> scan, ArchiveWork exe, string display, string entryName, long size)
      {
        string relative = display.Length == 0 ? entryName : display + "/" + entryName;
        HashContainer(scan, new SourceFile(relative, size));
        ArchiveWork nested = new()
        {
          Prefix = display,
          Depth = exe.Depth + 1,
          Size = size,
          ContainerHashed = true,
          Formats = [ArchiveFormats.Cab],
          ReleaseReserved = scan.ReleaseNested,
        };
        HandOff(nested);
        scan.AddArchive(nested);
      }

      public void Abort()
      {
        if (_settled)
        {
          return;
        }

        _settled = true;
        _inner?.Dispose();
        _inner = null;
        long reserved = _reserved;
        _reserved = 0;
        _scan.ReleaseNested(reserved);
        if (_tempDirectory is not null)
        {
          ScratchSpace.Delete(_tempDirectory);
          _tempDirectory = null;
        }
      }

      public override bool CanRead => false;

      public override bool CanSeek => false;

      public override bool CanWrite => true;

      public override long Length => throw new NotSupportedException();

      public override long Position
      {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
      }

      public override void Flush()
      {
        _inner?.Flush();
      }

      public override int Read(byte[] buffer, int offset, int count)
      {
        throw new NotSupportedException();
      }

      public override long Seek(long offset, SeekOrigin origin)
      {
        throw new NotSupportedException();
      }

      public override void SetLength(long value)
      {
        throw new NotSupportedException();
      }

      public override void Write(byte[] buffer, int offset, int count)
      {
        _inner!.Write(buffer, offset, count);
      }

      public override void Write(ReadOnlySpan<byte> buffer)
      {
        _inner!.Write(buffer);
      }

      private void HandOff(ArchiveWork nested)
      {
        if (_settled)
        {
          return;
        }

        _settled = true;
        if (_inner is MemoryStream memory)
        {
          memory.Position = 0;
          nested.OwnedStream = memory;
          nested.ReservedBytes = _reserved;
          _inner = null;
          _reserved = 0;
          return;
        }

        _inner?.Dispose();
        _inner = null;
        nested.DiskPath = _diskPath;
        nested.TempDirectory = _tempDirectory;
        _tempDirectory = null;
      }
    }

    private sealed class OpenSink
    {
      private readonly Action _commit;
      private readonly Action _abort;

      public OpenSink(ISequentialOutStream stream, Action commit, Action abort)
      {
        Stream = stream;
        _commit = commit;
        _abort = abort;
      }

      public ISequentialOutStream Stream { get; }

      public void Commit()
      {
        _commit();
      }

      public void Abort()
      {
        _abort();
      }
    }

    private sealed class SinkState
    {
      private OpenSink? _sink;

      public void Arm(OpenSink sink)
      {
        _sink = sink;
      }

      public void Commit()
      {
        OpenSink? sink = _sink;
        _sink = null;
        if (sink is null)
        {
          return;
        }

        try
        {
          sink.Commit();
        }
        catch
        {
          sink.Abort();
          throw;
        }
      }

      public void Abort()
      {
        OpenSink? sink = _sink;
        _sink = null;
        sink?.Abort();
      }
    }
  }
}
