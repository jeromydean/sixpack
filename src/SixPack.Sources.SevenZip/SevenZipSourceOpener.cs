using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using SixPack.Core.Sources;

namespace SixPack.Sources.SevenZip;

public sealed class SevenZipSourceOpener : ISourceOpener
{
  public const long DefaultInlineLimitBytes = 64L * 1024 * 1024;

  private static readonly Dictionary<string, string> Formats = new(StringComparer.OrdinalIgnoreCase)
  {
    [".zip"] = "Zip",
    [".msix"] = "MSIX",
    [".appx"] = "AppX",
    [".msixbundle"] = "MSIX bundle",
    [".appxbundle"] = "AppX bundle",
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

    if (ArchiveFormats.IsCabinetExtension(extension))
    {
      return new SourceDescription(path, SourceKind.Archive, "Cabinet");
    }

    if (ArchivePaths.IsExe(path) && ArchivePaths.LooksLikeIExpress(path))
    {
      return new SourceDescription(path, SourceKind.Archive, "Self-extractor");
    }

    if (ArchivePaths.LooksLikeMicrosoftExpand(path))
    {
      return new SourceDescription(path, SourceKind.Archive, "Microsoft Expand");
    }

    if (ArchivePaths.LooksLikeInstallShield(path))
    {
      return new SourceDescription(path, SourceKind.Archive, "InstallShield");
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

    if (ArchivePaths.LooksLikeInstallShield(path))
    {
      return ListInstallShield(path);
    }

    try
    {
      using (ArchiveSession session = ArchiveSession.Open(path))
      {
        List<SourceFile> files = [];
        uint count = session.Count;
        for (uint index = 0; index < count; index++)
        {
          ArchiveItem item = session.GetItem(index);
          if (item.IsFolder)
          {
            continue;
          }

          files.Add(new SourceFile(ArchivePaths.Normalize(item.Name), item.Size));
        }

        return files;
      }
    }
    catch (ArchiveOpenException ex)
    {
      throw new InvalidOperationException(ex.Message, ex);
    }
    catch (COMException ex)
    {
      throw new InvalidOperationException($"Could not open {Path.GetFileName(path)}.", ex);
    }
  }

  public Stream OpenRead(string path, string relativePath)
  {
    SourceDescription description = Describe(path);
    if (description.Kind == SourceKind.Directory)
    {
      return File.OpenRead(ArchivePaths.CombineInsideRoot(path, relativePath));
    }

    if (description.Kind is SourceKind.Missing)
    {
      throw new InvalidOperationException($"Source was not found: {path}");
    }

    if (ArchivePaths.LooksLikeInstallShield(path))
    {
      return OpenInstallShield(path, relativePath);
    }

    string normalized = ArchivePaths.Normalize(relativePath);
    string tempDirectory = ScratchSpace.Create();
    string tempFile = Path.Combine(tempDirectory, "entry.bin");
    try
    {
      using (ArchiveSession session = ArchiveSession.Open(path))
      {
        uint? match = null;
        uint count = session.Count;
        for (uint index = 0; index < count; index++)
        {
          ArchiveItem item = session.GetItem(index);
          if (item.IsFolder)
          {
            continue;
          }

          if (string.Equals(ArchivePaths.Normalize(item.Name), normalized, StringComparison.OrdinalIgnoreCase))
          {
            if (item.IsEncrypted)
            {
              throw new InvalidOperationException("This archive is encrypted. SixPack cannot read it.");
            }

            match = index;
            break;
          }
        }

        if (match is null)
        {
          throw new FileNotFoundException($"'{relativePath}' was not found in {path}.");
        }

        using (FileStream output = File.Create(tempFile))
        {
          StreamOut writer = new(output);
          session.Extract([match.Value], (_, _) => writer, (_, _) => { });
        }
      }

      return new TempFileStream(tempFile, tempDirectory);
    }
    catch (ArchiveOpenException ex)
    {
      ScratchSpace.Delete(tempDirectory);
      throw new InvalidOperationException(ex.Message, ex);
    }
    catch (COMException ex)
    {
      ScratchSpace.Delete(tempDirectory);
      throw new InvalidOperationException($"Could not open {Path.GetFileName(path)}.", ex);
    }
    catch
    {
      ScratchSpace.Delete(tempDirectory);
      throw;
    }
  }

  private static IReadOnlyList<SourceFile> ListInstallShield(string path)
  {
    using (FileStream stream = File.OpenRead(path))
    {
      InstallShieldKind kind = InstallShieldArchive.Detect(stream);
      IReadOnlyList<InstallShieldMember> members = InstallShieldArchive.Read(stream, kind);
      List<SourceFile> files = [];
      foreach (InstallShieldMember member in members)
      {
        files.Add(new SourceFile(member.Name, member.UncompressedSize));
      }

      return files;
    }
  }

  private static Stream OpenInstallShield(string path, string relativePath)
  {
    string normalized = ArchivePaths.Normalize(relativePath);
    using (FileStream stream = File.OpenRead(path))
    {
      InstallShieldKind kind = InstallShieldArchive.Detect(stream);
      IReadOnlyList<InstallShieldMember> members = InstallShieldArchive.Read(stream, kind);
      foreach (InstallShieldMember member in members)
      {
        if (!string.Equals(member.Name, normalized, StringComparison.OrdinalIgnoreCase))
        {
          continue;
        }

        byte[] bytes = InstallShieldArchive.ReadBytes(stream, member);
        string tempDirectory = ScratchSpace.Create();
        string tempFile = Path.Combine(tempDirectory, "entry.bin");
        File.WriteAllBytes(tempFile, bytes);
        return new TempFileStream(tempFile, tempDirectory);
      }
    }

    throw new FileNotFoundException($"'{relativePath}' was not found in {path}.");
  }

  public void ReadEach<T>(string path, Func<SourceFile, Stream, T> read, Action<SourceFile, T> collect, Action<SourceFile, SourceReadNotice>? starting = null, CancellationToken cancellationToken = default)
  {
    SevenZipScan.Run(path, _inlineLimitBytes, read, collect, starting, cancellationToken);
  }

  public void ReadEach(string path, Action<SourceFile, Stream> consume, Action<SourceFile, SourceReadNotice>? starting = null)
  {
    object gate = new();
    ReadEach<int>(path, (file, stream) =>
    {
      lock (gate)
      {
        consume(file, stream);
      }

      return 0;
    }, static (_, _) => { }, starting);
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
}

internal static class ArchivePaths
{
  public static bool IsArchiveExtension(string path)
  {
    string extension = Path.GetExtension(path);
    if (extension.Length == 0 || IsExe(path))
    {
      return false;
    }

    return ArchiveFormats.ForExtension(extension).Length > 0;
  }

  public static bool IsExe(string path)
  {
    return Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase);
  }

  public static bool IsInstaller(string path)
  {
    string extension = Path.GetExtension(path);
    return extension.Equals(".msi", StringComparison.OrdinalIgnoreCase)
      || extension.Equals(".msm", StringComparison.OrdinalIgnoreCase);
  }

  public static bool IsZName(string path)
  {
    return Path.GetExtension(path).Equals(".z", StringComparison.OrdinalIgnoreCase);
  }

  public static bool LooksLikeInstallShield(string path)
  {
    return LooksLikeInstallShieldZ(path) || LooksLikeInstallShieldInstaller(path);
  }

  public static bool LooksLikeInstallShieldZ(string path)
  {
    return IsZName(path) && FileHasSignature(path, InstallShieldSignatures.Z);
  }

  public static bool LooksLikeInstallShieldInstaller(string path)
  {
    return IsExpandName(path) && FileHasSignature(path, InstallShieldSignatures.Installer);
  }

  public static bool HasSignature(Stream stream, ReadOnlySpan<byte> signature)
  {
    long position = 0;
    if (stream.CanSeek)
    {
      position = stream.Position;
      stream.Position = 0;
    }

    byte[] buffer = new byte[signature.Length];
    int read = stream.Read(buffer, 0, buffer.Length);
    if (stream.CanSeek)
    {
      stream.Position = position;
    }

    return InstallShieldSignatures.StartsWith(buffer.AsSpan(0, read), signature);
  }

  private static bool FileHasSignature(string path, ReadOnlySpan<byte> signature)
  {
    try
    {
      using (FileStream stream = File.OpenRead(path))
      {
        return HasSignature(stream, signature);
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

  public static bool IsExpandName(string path)
  {
    string extension = Path.GetExtension(path);
    return extension.Length > 1 && extension[^1] == '_';
  }

  public static bool LooksLikeMicrosoftExpand(string path)
  {
    if (!IsExpandName(path))
    {
      return false;
    }

    try
    {
      using (FileStream stream = File.OpenRead(path))
      {
        return HasSzddSignature(stream);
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

  public static bool HasSzddSignature(Stream stream)
  {
    long position = 0;
    if (stream.CanSeek)
    {
      position = stream.Position;
      stream.Position = 0;
    }

    Span<byte> signature = stackalloc byte[9];
    int read = stream.Read(signature);
    if (stream.CanSeek)
    {
      stream.Position = position;
    }

    return read == 9
      && signature[0] == 0x53
      && signature[1] == 0x5A
      && signature[2] == 0x44
      && signature[3] == 0x44
      && signature[4] == 0x88
      && signature[5] == 0xF0
      && signature[6] == 0x27
      && signature[7] == 0x33
      && signature[8] == 0x41;
  }

  public static bool LooksLikeIExpress(string path)
  {
    try
    {
      using (FileStream stream = File.OpenRead(path))
      {
        return HasExtractOpt(stream);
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

  public static bool HasExtractOpt(Stream stream)
  {
    long position = 0;
    if (stream.CanSeek)
    {
      position = stream.Position;
      stream.Position = 0;
    }

    byte[] buffer = new byte[512 * 1024];
    int read = stream.Read(buffer, 0, buffer.Length);
    if (stream.CanSeek)
    {
      stream.Position = position;
    }

    return buffer.AsSpan(0, read).IndexOf("EXTRACTOPT"u8) >= 0;
  }

  public static string Normalize(string path)
  {
    string value = path.Replace('\\', '/').TrimStart('/');
    if (value.Length == 0 || value.Split('/').Contains("..") || Path.IsPathRooted(value))
    {
      throw new InvalidOperationException($"Archive entry escapes its root: {path}");
    }

    return value;
  }

  public static string CombineInsideRoot(string root, string relativePath)
  {
    string normalized = Normalize(relativePath);
    string fullRoot = Path.GetFullPath(root);
    string full = Path.GetFullPath(Path.Combine(fullRoot, normalized.Replace('/', Path.DirectorySeparatorChar)));
    string rootWithSeparator = fullRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    if (!full.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
    {
      throw new InvalidOperationException($"Path escapes its root: {relativePath}");
    }

    return full;
  }

  public static string NestedFileName(string entryName)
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
