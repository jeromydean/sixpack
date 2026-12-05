using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.ExceptionServices;
using SevenZipExtractor;
using SixPack.Core.Sources;

namespace SixPack.Sources.SevenZip;

public sealed class SevenZipSourceOpener : ISourceOpener
{
  public const long DefaultInlineLimitBytes = 32L * 1024 * 1024;
  private const int MaxArchiveDepth = 8;
  private const int MaxLeafFiles = 100_000;

  private static readonly Dictionary<string, string> Formats = new(StringComparer.OrdinalIgnoreCase)
  {
    [".zip"] = "Zip",
    [".7z"] = "7z",
    [".iso"] = "ISO",
    [".rar"] = "RAR",
    [".cab"] = "Cabinet",
    [".tar"] = "Tar",
    [".gz"] = "GZip",
    [".tgz"] = "Tar",
    [".bz2"] = "BZip2",
    [".xz"] = "XZ",
    [".wim"] = "WIM",
    [".img"] = "Disc image",
    [".msi"] = "Installer",
    [".msm"] = "Installer",
  };

  private static readonly AsyncLocal<LeafQueue?> CurrentLeaves = new();

  private readonly long _inlineLimitBytes;

  public SevenZipSourceOpener()
    : this(DefaultInlineLimitBytes)
  {
  }

  public SevenZipSourceOpener(long inlineLimitBytes)
  {
    _inlineLimitBytes = inlineLimitBytes;
  }

  public SourceDescription Describe(string path)
  {
    if (Directory.Exists(path))
    {
      return new SourceDescription(path, SourceKind.Directory, "Folder");
    }

    if (!File.Exists(path))
    {
      return new SourceDescription(path, SourceKind.Missing, "Missing");
    }

    string extension = Path.GetExtension(path);
    if (Formats.TryGetValue(extension, out string? format))
    {
      return new SourceDescription(path, SourceKind.Archive, format);
    }

    if (IsSelfExtractor(path) && LooksLikeIExpress(path))
    {
      return new SourceDescription(path, SourceKind.Archive, "Self-extractor");
    }

    return new SourceDescription(path, SourceKind.Unknown, "File");
  }

  public IReadOnlyList<SourceFile> List(string path)
  {
    SourceDescription description = Describe(path);
    if (description.Kind == SourceKind.Directory)
    {
      return ListDirectory(path);
    }

    if (description.Kind is SourceKind.Missing)
    {
      throw new InvalidOperationException($"Source was not found: {path}");
    }

    try
    {
      using (OpenedArchive opened = OpenForRead(path))
      {
        List<SourceFile> files = [];
        foreach (Entry entry in opened.Archive.Entries)
        {
          if (entry.IsFolder)
          {
            continue;
          }

          files.Add(new SourceFile(NormalizeRelative(entry.FileName), ToLong(entry.Size)));
        }

        return files;
      }
    }
    catch (SevenZipException ex)
    {
      throw new InvalidOperationException(ex.Message, ex);
    }
  }

  public Stream OpenRead(string path, string relativePath)
  {
    SourceDescription description = Describe(path);
    if (description.Kind == SourceKind.Directory)
    {
      return File.OpenRead(CombineInsideRoot(path, relativePath));
    }

    if (description.Kind is SourceKind.Missing)
    {
      throw new InvalidOperationException($"Source was not found: {path}");
    }

    string normalized = NormalizeRelative(relativePath);
    string tempDirectory = ScratchSpace.Create();
    string tempFile = Path.Combine(tempDirectory, "entry.bin");
    try
    {
      using (OpenedArchive opened = OpenForRead(path))
      {
        Entry? match = null;
        foreach (Entry entry in opened.Archive.Entries)
        {
          if (!entry.IsFolder && string.Equals(NormalizeRelative(entry.FileName), normalized, StringComparison.OrdinalIgnoreCase))
          {
            match = entry;
            break;
          }
        }

        if (match is null)
        {
          throw new FileNotFoundException($"'{relativePath}' was not found in {path}.");
        }

        if (match.IsEncrypted)
        {
          throw new InvalidOperationException("This archive is encrypted. SixPack cannot read it.");
        }

        ExtractToFile(match, tempFile);
      }

      return new TempFileStream(tempFile, tempDirectory);
    }
    catch (Exception ex)
    {
      ScratchSpace.Delete(tempDirectory);
      if (ex is SevenZipException)
      {
        throw new InvalidOperationException(ex.Message, ex);
      }

      throw;
    }
  }

  public void ReadEach(string path, Action<SourceFile, Stream> consume, Action<SourceFile, SourceReadNotice>? starting = null)
  {
    LeafQueue queue = new(consume);
    LeafQueue? previous = CurrentLeaves.Value;
    CurrentLeaves.Value = queue;
    try
    {
      ScratchSpace.SweepInactive();
      try
      {
        int leaves = 0;
        ReadPath(path, "", 0, ref leaves, consume, starting);
      }
      finally
      {
        queue.Complete();
      }
    }
    finally
    {
      CurrentLeaves.Value = previous;
      ScratchSpace.SweepInactive();
    }
  }

  private void ReadPath(string path, string prefix, int depth, ref int leaves, Action<SourceFile, Stream> consume, Action<SourceFile, SourceReadNotice>? starting)
  {
    SourceDescription description = Describe(path);
    if (description.Kind == SourceKind.Directory)
    {
      ReadDirectory(path, prefix, depth, ref leaves, consume, starting);
      return;
    }

    if (description.Kind == SourceKind.Missing)
    {
      throw new InvalidOperationException($"Source was not found: {path}");
    }

    if (description.Kind == SourceKind.Archive)
    {
      if (TryExpand(path, prefix, depth, ref leaves, consume, starting))
      {
        return;
      }

      if (!IsSelfExtractor(path))
      {
        throw new InvalidOperationException($"Could not open {Path.GetFileName(path)}.");
      }
    }

    string relative = prefix.Length == 0 ? Path.GetFileName(path) : prefix;
    FileInfo info = new(path);
    ReadLeafFromPath(path, new SourceFile(relative, info.Length), ref leaves, consume, starting);
  }

  private void ReadDirectory(string path, string prefix, int depth, ref int leaves, Action<SourceFile, Stream> consume, Action<SourceFile, SourceReadNotice>? starting)
  {
    EnumerationOptions options = new()
    {
      RecurseSubdirectories = true,
      IgnoreInaccessible = true,
      AttributesToSkip = FileAttributes.ReparsePoint,
    };
    string root = Path.GetFullPath(path);
    foreach (string full in Directory.EnumerateFiles(root, "*", options))
    {
      string relative = Path.GetRelativePath(root, full).Replace('\\', '/');
      if (prefix.Length > 0)
      {
        relative = prefix + "/" + relative;
      }

      FileInfo info = new(full);
      DispatchFile(full, new SourceFile(relative, info.Length), depth, ref leaves, consume, starting);
    }
  }

  private void DispatchFile(string fullPath, SourceFile file, int depth, ref int leaves, Action<SourceFile, Stream> consume, Action<SourceFile, SourceReadNotice>? starting)
  {
    if (depth < MaxArchiveDepth && IsSelfExtractor(file.RelativePath) && LooksLikeIExpress(fullPath))
    {
      starting?.Invoke(file, SourceReadNotice.Archive);
      if (TryExpand(fullPath, file.RelativePath, depth, ref leaves, consume, starting))
      {
        return;
      }
    }
    else if (depth < MaxArchiveDepth && IsArchive(file.RelativePath))
    {
      starting?.Invoke(file, SourceReadNotice.Archive);
      if (TryExpand(fullPath, file.RelativePath, depth, ref leaves, consume, starting))
      {
        return;
      }
    }

    ReadLeafFromPath(fullPath, file, ref leaves, consume, starting);
  }

  private bool TryExpand(string archivePath, string prefix, int depth, ref int leaves, Action<SourceFile, Stream> consume, Action<SourceFile, SourceReadNotice>? starting)
  {
    OpenedArchive opened;
    try
    {
      opened = OpenForRead(archivePath);
    }
    catch (SevenZipException ex)
    {
      if (IsSelfExtractor(archivePath) || prefix.Length > 0)
      {
        return false;
      }

      throw new InvalidOperationException(ex.Message, ex);
    }
    catch (KeyNotFoundException ex)
    {
      if (IsSelfExtractor(archivePath) || prefix.Length > 0)
      {
        return false;
      }

      throw new InvalidOperationException(ex.Message, ex);
    }

    using (opened)
    {
      if (IsSelfExtractor(archivePath))
      {
        return TryExpandCabinetResource(opened.Archive, archivePath, prefix, depth, ref leaves, consume, starting);
      }

      int before = leaves;
      string displayPrefix = prefix.Length == 0 ? Path.GetFileName(archivePath) : prefix;
      try
      {
        ReadEntries(opened.Archive, displayPrefix, depth, ref leaves, consume, starting, IsInstallerDatabase(archivePath));
      }
      catch (SevenZipException) when (prefix.Length > 0 && leaves == before)
      {
        return false;
      }
      catch (SevenZipException ex)
      {
        throw new InvalidOperationException(ex.Message, ex);
      }
    }

    return true;
  }

  private bool TryExpandCabinetResource(ArchiveFile archive, string archivePath, string prefix, int depth, ref int leaves, Action<SourceFile, Stream> consume, Action<SourceFile, SourceReadNotice>? starting)
  {
    Entry? cabinet = null;
    foreach (Entry entry in archive.Entries)
    {
      if (entry.IsFolder)
      {
        continue;
      }

      string name = NormalizeRelative(entry.FileName);
      if (name.EndsWith("RCDATA/CABINET", StringComparison.OrdinalIgnoreCase))
      {
        cabinet = entry;
        break;
      }
    }

    if (cabinet is null)
    {
      return false;
    }

    if (cabinet.IsEncrypted)
    {
      throw new InvalidOperationException("This archive is encrypted. SixPack cannot read it.");
    }

    string innerPrefix = prefix.Length == 0 ? Path.GetFileName(archivePath) : prefix;
    string directory = ScratchSpace.Create();
    try
    {
      string extracted = Path.Combine(directory, "nested.cab");
      ExtractToFile(cabinet, extracted);
      if (!TryExpand(extracted, innerPrefix, depth + 1, ref leaves, consume, starting))
      {
        throw new InvalidOperationException($"Could not open the cabinet inside {Path.GetFileName(archivePath)}.");
      }
    }
    finally
    {
      ScratchSpace.Delete(directory);
    }

    return true;
  }

  private void ReadEntries(ArchiveFile archive, string prefix, int depth, ref int leaves, Action<SourceFile, Stream> consume, Action<SourceFile, SourceReadNotice>? starting, bool skipInstallerTables)
  {
    foreach (Entry entry in archive.Entries)
    {
      if (entry.IsFolder)
      {
        continue;
      }

      if (entry.IsEncrypted)
      {
        throw new InvalidOperationException("This archive is encrypted. SixPack cannot read it.");
      }

      string name = NormalizeRelative(entry.FileName);
      if (skipInstallerTables && name.StartsWith('!'))
      {
        continue;
      }

      string relative = prefix.Length == 0 ? name : prefix + "/" + name;
      SourceFile file = new(relative, ToLong(entry.Size));
      if (depth + 1 < MaxArchiveDepth && IsArchive(relative))
      {
        starting?.Invoke(file, SourceReadNotice.Archive);
        string directory = ScratchSpace.Create();
        try
        {
          string extracted = Path.Combine(directory, NestedFileName(name));
          ExtractToFile(entry, extracted);
          if (!TryExpand(extracted, relative, depth + 1, ref leaves, consume, starting))
          {
            ReadLeafFromPath(extracted, file, ref leaves, consume, starting, overlap: false);
          }
        }
        finally
        {
          ScratchSpace.Delete(directory);
        }

        continue;
      }

      ReadLeafEntry(entry, file, ref leaves, consume, starting);
    }
  }

  private void ReadLeafEntry(Entry entry, SourceFile file, ref int leaves, Action<SourceFile, Stream> consume, Action<SourceFile, SourceReadNotice>? starting)
  {
    CountLeaf(ref leaves);
    starting?.Invoke(file, SourceReadNotice.File);
    LeafQueue? queue = CurrentLeaves.Value;
    if (queue is null)
    {
      if (ToLong(entry.Size) <= _inlineLimitBytes)
      {
        using (MemoryStream memory = new())
        {
          ExtractToStream(entry, memory);
          memory.Position = 0;
          consume(file, memory);
        }
      }
      else
      {
        string fallbackDirectory = ScratchSpace.Create();
        try
        {
          string extracted = Path.Combine(fallbackDirectory, "entry.bin");
          ExtractToFile(entry, extracted);
          using (FileStream fallbackStream = File.OpenRead(extracted))
          {
            consume(file, fallbackStream);
          }
        }
        finally
        {
          ScratchSpace.Delete(fallbackDirectory);
        }
      }

      return;
    }

    queue.Acquire();
    bool submitted = false;
    if (ToLong(entry.Size) <= _inlineLimitBytes)
    {
      MemoryStream memory = new();
      try
      {
        ExtractToStream(entry, memory);
        memory.Position = 0;
        queue.Submit(file, memory, memory.Dispose);
        submitted = true;
      }
      finally
      {
        if (!submitted)
        {
          memory.Dispose();
          queue.Abandon();
        }
      }

      return;
    }

    string directory = ScratchSpace.Create();
    FileStream? stream = null;
    try
    {
      string extracted = Path.Combine(directory, "entry.bin");
      ExtractToFile(entry, extracted);
      stream = File.OpenRead(extracted);
      queue.Submit(file, stream, () =>
      {
        stream.Dispose();
        ScratchSpace.Delete(directory);
      });
      submitted = true;
    }
    finally
    {
      if (!submitted)
      {
        stream?.Dispose();
        ScratchSpace.Delete(directory);
        queue.Abandon();
      }
    }
  }

  private static void ReadLeafFromPath(string fullPath, SourceFile file, ref int leaves, Action<SourceFile, Stream> consume, Action<SourceFile, SourceReadNotice>? starting, bool overlap = true)
  {
    CountLeaf(ref leaves);
    starting?.Invoke(file, SourceReadNotice.File);
    LeafQueue? queue = CurrentLeaves.Value;
    if (!overlap || queue is null)
    {
      using (FileStream inline = File.OpenRead(fullPath))
      {
        consume(file, inline);
      }

      return;
    }

    queue.Acquire();
    bool submitted = false;
    FileStream? stream = null;
    try
    {
      stream = File.OpenRead(fullPath);
      queue.Submit(file, stream, stream.Dispose);
      submitted = true;
    }
    finally
    {
      if (!submitted)
      {
        stream?.Dispose();
        queue.Abandon();
      }
    }
  }

  private static void CountLeaf(ref int leaves)
  {
    leaves++;
    if (leaves > MaxLeafFiles)
    {
      throw new InvalidOperationException($"This source expanded into more than {MaxLeafFiles:N0} files, so SixPack stopped.");
    }
  }

  private static bool IsArchive(string path)
  {
    return Formats.ContainsKey(Path.GetExtension(path));
  }

  private static bool IsInstallerDatabase(string path)
  {
    string extension = Path.GetExtension(path);
    return extension.Equals(".msi", StringComparison.OrdinalIgnoreCase)
      || extension.Equals(".msm", StringComparison.OrdinalIgnoreCase);
  }

  private static bool IsSelfExtractor(string path)
  {
    return Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase);
  }

  private static bool LooksLikeIExpress(string path)
  {
    try
    {
      using (FileStream stream = File.OpenRead(path))
      {
        byte[] buffer = new byte[512 * 1024];
        int read = stream.Read(buffer, 0, buffer.Length);
        return IndexOfAscii(buffer, read, "EXTRACTOPT") >= 0;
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

  private static int IndexOfAscii(byte[] buffer, int length, string text)
  {
    if (text.Length == 0 || length < text.Length)
    {
      return -1;
    }

    int last = length - text.Length;
    for (int i = 0; i <= last; i++)
    {
      int matched = 0;
      while (matched < text.Length && buffer[i + matched] == (byte)text[matched])
      {
        matched++;
      }

      if (matched == text.Length)
      {
        return i;
      }
    }

    return -1;
  }

  private static string NestedFileName(string entryName)
  {
    string extension = Path.GetExtension(entryName);
    if (extension.Length < 2 || extension.Length > 8)
    {
      return "nested.bin";
    }

    for (int i = 1; i < extension.Length; i++)
    {
      if (!char.IsAsciiLetterOrDigit(extension[i]))
      {
        return "nested.bin";
      }
    }

    return "nested" + extension;
  }

  private static OpenedArchive OpenForRead(string path)
  {
    string library = SevenZipLibrary.Locate();
    if (!IsInstallerDatabase(path))
    {
      return new OpenedArchive(new ArchiveFile(path, library), null);
    }

    FileStream stream = File.OpenRead(path);
    try
    {
      return new OpenedArchive(new ArchiveFile(stream, SevenZipFormat.Compound, library), stream);
    }
    catch
    {
      stream.Dispose();
      throw;
    }
  }

  private static void ExtractToStream(Entry entry, Stream stream)
  {
    try
    {
      entry.Extract(stream);
    }
    catch (SevenZipException ex)
    {
      throw new InvalidOperationException(ex.Message, ex);
    }
  }

  private static void ExtractToFile(Entry entry, string file)
  {
    using (FileStream stream = File.Create(file))
    {
      ExtractToStream(entry, stream);
    }
  }

  private static List<SourceFile> ListDirectory(string path)
  {
    EnumerationOptions options = new()
    {
      RecurseSubdirectories = true,
      IgnoreInaccessible = true,
      AttributesToSkip = FileAttributes.ReparsePoint,
    };
    string root = Path.GetFullPath(path);
    List<SourceFile> files = [];
    foreach (string file in Directory.EnumerateFiles(root, "*", options))
    {
      string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
      FileInfo info = new(file);
      files.Add(new SourceFile(relative, info.Length));
    }

    return files;
  }

  private static string CombineInsideRoot(string root, string relativePath)
  {
    string normalized = NormalizeRelative(relativePath);
    string fullRoot = Path.GetFullPath(root);
    string full = Path.GetFullPath(Path.Combine(fullRoot, normalized.Replace('/', Path.DirectorySeparatorChar)));
    string rootWithSeparator = fullRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    if (!full.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
    {
      throw new InvalidOperationException($"Path escapes its root: {relativePath}");
    }

    return full;
  }

  private static string NormalizeRelative(string path)
  {
    string value = path.Replace('\\', '/').TrimStart('/');
    if (value.Length == 0 || value.Split('/').Contains("..") || Path.IsPathRooted(value))
    {
      throw new InvalidOperationException($"Archive entry escapes its root: {path}");
    }

    return value;
  }

  private static long ToLong(ulong size)
  {
    if (size > long.MaxValue)
    {
      throw new InvalidOperationException("An archive entry is larger than this build of SixPack can hash.");
    }

    return (long)size;
  }
}

internal sealed class LeafQueue
{
  private readonly Action<SourceFile, Stream> _consume;
  private readonly BlockingCollection<Work> _pending = new();
  private readonly SemaphoreSlim _slots = new(2);
  private readonly Task _worker;
  private Exception? _error;

  public LeafQueue(Action<SourceFile, Stream> consume)
  {
    _consume = consume;
    _worker = Task.Run(Run);
  }

  public void Acquire()
  {
    _slots.Wait();
    if (Volatile.Read(ref _error) is Exception error)
    {
      _slots.Release();
      ExceptionDispatchInfo.Capture(error).Throw();
    }
  }

  public void Abandon()
  {
    _slots.Release();
  }

  public void Submit(SourceFile file, Stream stream, Action release)
  {
    _pending.Add(new Work(file, stream, release));
  }

  public void Complete()
  {
    _pending.CompleteAdding();
    try
    {
      _worker.GetAwaiter().GetResult();
    }
    finally
    {
      _pending.Dispose();
      _slots.Dispose();
    }

    if (Volatile.Read(ref _error) is Exception error)
    {
      ExceptionDispatchInfo.Capture(error).Throw();
    }
  }

  private void Run()
  {
    foreach (Work work in _pending.GetConsumingEnumerable())
    {
      try
      {
        if (Volatile.Read(ref _error) is null)
        {
          _consume(work.File, work.Stream);
        }
      }
      catch (Exception ex)
      {
        Interlocked.CompareExchange(ref _error, ex, null);
      }
      finally
      {
        work.Release();
        _slots.Release();
      }
    }
  }

  private readonly record struct Work(SourceFile File, Stream Stream, Action Release);
}

internal readonly struct OpenedArchive : IDisposable
{
  private readonly Stream? _stream;

  public OpenedArchive(ArchiveFile archive, Stream? stream)
  {
    Archive = archive;
    _stream = stream;
  }

  public ArchiveFile Archive { get; }

  public void Dispose()
  {
    Archive.Dispose();
    _stream?.Dispose();
  }
}

internal static class SevenZipLibrary
{
  public static string Locate()
  {
    string path = Path.Combine(AppContext.BaseDirectory, "x64", "7z.dll");
    if (!File.Exists(path))
    {
      throw new InvalidOperationException("7z.dll was not found next to SixPack.");
    }

    return path;
  }
}

internal static class ScratchSpace
{
  private static readonly object Gate = new();
  private static readonly HashSet<string> Active = new(StringComparer.OrdinalIgnoreCase);

  private static string Root => Path.Combine(Path.GetTempPath(), "SixPack");

  private static string Mine => Path.Combine(Root, Environment.ProcessId.ToString(CultureInfo.InvariantCulture));

  public static string Create()
  {
    string directory = Path.Combine(Mine, Guid.NewGuid().ToString("n"));
    lock (Gate)
    {
      Active.Add(directory);
      Directory.CreateDirectory(directory);
    }

    return directory;
  }

  public static void Delete(string directory)
  {
    lock (Gate)
    {
      Active.Remove(directory);
      TryDelete(directory);
    }
  }

  public static void SweepInactive()
  {
    lock (Gate)
    {
      SweepOtherProcesses();
      if (!Directory.Exists(Mine))
      {
        return;
      }

      string[] children;
      try
      {
        children = Directory.GetDirectories(Mine);
      }
      catch (IOException)
      {
        return;
      }
      catch (UnauthorizedAccessException)
      {
        return;
      }

      foreach (string child in children)
      {
        if (!Active.Contains(child))
        {
          TryDelete(child);
        }
      }
    }
  }

  private static void SweepOtherProcesses()
  {
    if (!Directory.Exists(Root))
    {
      return;
    }

    string[] children;
    try
    {
      children = Directory.GetDirectories(Root);
    }
    catch (IOException)
    {
      return;
    }
    catch (UnauthorizedAccessException)
    {
      return;
    }

    foreach (string child in children)
    {
      string name = Path.GetFileName(child);
      if (!int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out int processId))
      {
        TryDelete(child);
        continue;
      }

      if (processId == Environment.ProcessId)
      {
        continue;
      }

      if (!IsProcessRunning(processId))
      {
        TryDelete(child);
      }
    }
  }

  private static bool IsProcessRunning(int processId)
  {
    try
    {
      using (Process process = Process.GetProcessById(processId))
      {
        return !process.HasExited;
      }
    }
    catch (ArgumentException)
    {
      return false;
    }
    catch (InvalidOperationException)
    {
      return false;
    }
    catch (System.ComponentModel.Win32Exception)
    {
      return true;
    }
  }

  private static void TryDelete(string directory)
  {
    try
    {
      if (Directory.Exists(directory))
      {
        Directory.Delete(directory, recursive: true);
      }
    }
    catch (IOException)
    {
    }
    catch (UnauthorizedAccessException)
    {
    }
  }
}

internal sealed class TempFileStream : FileStream
{
  private readonly string _directory;

  public TempFileStream(string file, string directory)
    : base(file, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.None)
  {
    _directory = directory;
  }

  protected override void Dispose(bool disposing)
  {
    base.Dispose(disposing);
    if (disposing)
    {
      ScratchSpace.Delete(_directory);
    }
  }
}
