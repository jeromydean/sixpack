using SevenZipExtractor;
using SixPack.Core.Sources;

namespace SixPack.Sources.SevenZip;

public sealed class SevenZipSourceOpener : ISourceOpener
{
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
  };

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
      using (ArchiveFile archive = OpenArchive(path))
      {
        List<SourceFile> files = [];
        foreach (Entry entry in archive.Entries)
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
    string tempDirectory = Path.Combine(Path.GetTempPath(), "SixPack", Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(tempDirectory);
    string tempFile = Path.Combine(tempDirectory, "entry.bin");
    try
    {
      using (ArchiveFile archive = OpenArchive(path))
      {
        Entry? match = null;
        foreach (Entry entry in archive.Entries)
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

        match.Extract(tempFile);
      }

      return new TempFileStream(tempFile, tempDirectory);
    }
    catch (Exception ex)
    {
      if (Directory.Exists(tempDirectory))
      {
        Directory.Delete(tempDirectory, recursive: true);
      }

      if (ex is SevenZipException)
      {
        throw new InvalidOperationException(ex.Message, ex);
      }

      throw;
    }
  }

  private static ArchiveFile OpenArchive(string path)
  {
    return new ArchiveFile(path, SevenZipLibrary.Locate());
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

internal sealed class TempFileStream : FileStream
{
  private readonly string _directory;

  public TempFileStream(string file, string directory)
    : base(file, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.DeleteOnClose)
  {
    _directory = directory;
  }

  protected override void Dispose(bool disposing)
  {
    base.Dispose(disposing);
    if (!disposing)
    {
      return;
    }

    try
    {
      if (Directory.Exists(_directory))
      {
        Directory.Delete(_directory, recursive: true);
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
