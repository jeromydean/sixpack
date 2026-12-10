using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using SixPack.Core.Hashing;
using SixPack.Core.Inventory;
using SixPack.Core.Matching;
using SixPack.Core.Options;
using SixPack.Core.Sources;

namespace SixPack.Core.Packaging;

public sealed class PackageBuilder : IPackageBuilder
{
  private static readonly string[] PsfFileNames =
  [
    "PsfLauncher32.exe",
    "PsfRunDll32.exe",
    "PsfRuntime32.dll",
    "RegLegacyFixups32.dll",
    "OleRegistryReadFixup32.dll",
    "MsdevResourceFixup32.dll",
    "FileRedirectionFixup32.dll",
    "config.json",
  ];

  private readonly ISourceOpener _sources;
  private readonly IFileHasher _hasher;
  private readonly IInventory _inventory;
  private readonly InstalledWindowsFiles _windows;

  public PackageBuilder(ISourceOpener sources, IFileHasher hasher, IInventory inventory)
    : this(sources, hasher, inventory, new InstalledWindowsFiles())
  {
  }

  public PackageBuilder(ISourceOpener sources, IFileHasher hasher, IInventory inventory, InstalledWindowsFiles windows)
  {
    _sources = sources;
    _hasher = hasher;
    _inventory = inventory;
    _windows = windows;
  }

  public PackageBuildResult Build(PackageBuildRequest request, IProgress<PackageProgress>? progress = null)
  {
    return Build(request, PackageOptionSelection.For(request.EnabledOptions), progress);
  }

  internal PackageBuildResult Build(PackageBuildRequest request, PackageOptionSelection selection, IProgress<PackageProgress>? progress)
  {
    if (!_inventory.IsPublished)
    {
      throw new InvalidOperationException("The catalog is not published.");
    }

    if (string.IsNullOrWhiteSpace(request.OutputDirectory))
    {
      throw new ArgumentException("The output folder is required.", nameof(request));
    }

    string output = Path.GetFullPath(request.OutputDirectory);
    string layout = Path.Combine(output, "layout");
    Directory.CreateDirectory(output);
    if (Directory.Exists(layout))
    {
      Directory.Delete(layout, recursive: true);
    }

    Directory.CreateDirectory(layout);
    LayoutWork work = new();
    Report(progress, "Writing generated files.", headline: true);
    WriteGenerated(layout, work, selection);
    Report(progress, $"Wrote {work.Written:N0} generated files.", headline: true);
    CopySources(layout, request.SourcePaths, work, progress);
    Report(progress, "Checking Windows files.", headline: true);
    int windowsWritten = CopyWindows(layout, work);
    work.Written += windowsWritten;
    if (windowsWritten > 0)
    {
      Report(progress, $"Copied {windowsWritten:N0} Windows files.", headline: true);
    }

    SourceSafeDatabase.Result database = SourceSafeDatabase.TryCreate(layout);
    if (database.Ran)
    {
      Report(progress, database.Message, isError: !database.Created, headline: true);
    }

    Report(progress, "Writing the manifest and registry.", headline: true);
    PackageIcons.Result icons = WritePackageFiles(layout, request, selection, progress);
    List<InventoryEntry> missing = MissingRequired(work);
    List<string> manifestGaps = MissingManifestFiles(layout);
    string? package = null;
    bool signed = false;
    if (request.Pack && missing.Count == 0 && manifestGaps.Count == 0)
    {
      package = Pack(output, layout, progress);
      if (!string.IsNullOrWhiteSpace(request.PfxPath))
      {
        Sign(package, request.PfxPath, request.PfxPassword, progress);
        signed = true;
      }
    }

    bool layoutRemoved = package is not null && File.Exists(package) && RemoveLayout(layout, progress);
    string message = Describe(layout, package, signed, work.Written, missing, manifestGaps, icons, layoutRemoved);
    return new PackageBuildResult(layout, package, message, work.Written, missing);
  }

  private void WriteGenerated(string layout, LayoutWork work, PackageOptionSelection selection)
  {
    foreach (InventoryEntry entry in _inventory.Entries)
    {
      if (selection.Omits(entry.RelativePath))
      {
        continue;
      }

      InventoryEntry current = selection.Apply(entry);
      if (EmptyFiles.CanCreate(current))
      {
        WriteBytes(layout, current.RelativePath, []);
        work.Written++;
        continue;
      }

      byte[]? created = CreatedContent(current);
      if (created is not null)
      {
        created = selection.AdjustText(current.RelativePath, created);
        WriteBytes(layout, current.RelativePath, created);
        work.Written++;
        continue;
      }

      string key = current.Sha256.ToLowerInvariant();
      if (!work.Pending.TryGetValue(key, out List<InventoryEntry>? list))
      {
        list = [];
        work.Pending.Add(key, list);
      }

      list.Add(current);
    }

    work.PendingHashes = work.Pending.Count;
  }

  private void CopySources(string layout, IReadOnlyList<string> sourcePaths, LayoutWork work, IProgress<PackageProgress>? progress)
  {
    string tempRoot = Path.Combine(Path.GetTempPath(), "sixpack-layout-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(tempRoot);
    object reportGate = new();
    long[] lastReport = [0];
    try
    {
      foreach (string source in sourcePaths)
      {
        if (string.IsNullOrWhiteSpace(source))
        {
          continue;
        }

        SourceDescription description = _sources.Describe(source);
        if (description.Kind == SourceKind.Missing)
        {
          throw new InvalidOperationException($"Source was not found: {source}");
        }

        Report(progress, $"Reading {source}", headline: true);
        int laidOutAtStart = work.Written;
        _sources.ReadEach(
          source,
          (_, stream) => CopyToSpool(stream, tempRoot, work),
          (file, spool) =>
          {
            if (spool is null)
            {
              return;
            }

            try
            {
              work.Written += Place(layout, spool.Hash, spool.Path, work);
              NoteReading(progress, reportGate, lastReport, $"{file.RelativePath} — {work.Written:N0} laid out", force: false);
            }
            finally
            {
              TryDelete(spool.Path);
            }
          },
          (file, notice) =>
          {
            if (notice == SourceReadNotice.Archive)
            {
              NoteReading(progress, reportGate, lastReport, $"Opening {file.RelativePath}", force: true);
            }
          });
        Report(progress, $"Finished {source}. {work.Written - laidOutAtStart:N0} new files, {work.Written:N0} laid out.", headline: true);
      }
    }
    finally
    {
      try
      {
        if (Directory.Exists(tempRoot))
        {
          Directory.Delete(tempRoot, recursive: true);
        }
      }
      catch (IOException)
      {
      }
    }
  }

  private int CopyWindows(string layout, LayoutWork work)
  {
    int written = 0;
    List<InventoryEntry> snapshot = work.Pending.SelectMany(pair => pair.Value).ToList();
    foreach (InventoryEntry entry in snapshot)
    {
      if (!work.Pending.ContainsKey(entry.Sha256))
      {
        continue;
      }

      if (InstalledWindowsFiles.IsControlBackup(entry.RelativePath))
      {
        continue;
      }

      foreach (string candidate in _windows.Candidates(entry.RelativePath))
      {
        if (!File.Exists(candidate))
        {
          continue;
        }

        string hash;
        using (FileStream stream = File.OpenRead(candidate))
        {
          hash = _hasher.Hash(stream);
        }

        if (hash.Equals(entry.Sha256, StringComparison.OrdinalIgnoreCase))
        {
          written += Place(layout, hash, candidate, work);
          break;
        }
      }
    }

    List<InventoryEntry> backups = work.Pending
      .SelectMany(pair => pair.Value)
      .Where(entry => InstalledWindowsFiles.IsControlBackup(entry.RelativePath))
      .ToList();
    foreach (InventoryEntry entry in backups)
    {
      string? source = _windows.ControlBackup(entry.RelativePath);
      if (source is null || !File.Exists(source))
      {
        continue;
      }

      WritePayload(layout, entry.RelativePath, source);
      RemoveEntry(work, entry);
      written++;
    }

    return written;
  }

  private static void ApplyOptionRegistry(string layout, PackageOptionSelection selection)
  {
    Dictionary<string, List<OptionRegistryKey>> byHive = new(StringComparer.OrdinalIgnoreCase);
    foreach (OptionRegistryKey key in selection.KeysToRemove)
    {
      if (!byHive.TryGetValue(key.HiveFile, out List<OptionRegistryKey>? keys))
      {
        keys = [];
        byHive.Add(key.HiveFile, keys);
      }

      keys.Add(key);
    }

    foreach ((string hiveFile, List<OptionRegistryKey> keys) in byHive)
    {
      OptionalRegistry.Remove(Path.Combine(layout, hiveFile), keys);
    }

    Dictionary<string, List<OptionRegistryValue>> valuesByHive = new(StringComparer.OrdinalIgnoreCase);
    foreach (OptionRegistryValue value in selection.ValuesToSet)
    {
      if (!valuesByHive.TryGetValue(value.HiveFile, out List<OptionRegistryValue>? values))
      {
        values = [];
        valuesByHive.Add(value.HiveFile, values);
      }

      values.Add(value);
    }

    foreach ((string hiveFile, List<OptionRegistryValue> values) in valuesByHive)
    {
      OptionalRegistry.Set(Path.Combine(layout, hiveFile), values);
    }
  }

  private static PackageIcons.Result WritePackageFiles(string layout, PackageBuildRequest request, PackageOptionSelection selection, IProgress<PackageProgress>? progress)
  {
    string manifestPath = Path.Combine(layout, "AppxManifest.xml");
    using (Stream stream = PackageManifestTemplate.Open())
    {
      PackageManifestEditor.Write(stream, manifestPath, request.Publisher, request.Version);
    }

    CopyStream(PackageHiveTemplates.OpenRegistry(), Path.Combine(layout, "Registry.dat"));
    CopyStream(PackageHiveTemplates.OpenUser(), Path.Combine(layout, "User.dat"));
    CopyStream(PackageHiveTemplates.OpenUserClasses(), Path.Combine(layout, "UserClasses.dat"));
    ApplyOptionRegistry(layout, selection);
    string manifest = File.ReadAllText(manifestPath);
    using (Stream logo = LogoTiles.Open())
    {
      LogoTiles.WriteAssets(Path.Combine(layout, "Assets"), logo, AssetNames(manifest));
    }

    AppInstallerUx.Write(layout);

    Report(progress, "Reading program icons.", headline: true);
    string psfDirectory = request.PsfDirectory ?? Path.Combine(AppContext.BaseDirectory, "psf");
    PackageIcons.Result icons = PackageIcons.Replace(layout, manifestPath, psfDirectory);
    Report(progress, "Copying the package support files.", headline: true);
    CopyPsf(psfDirectory, layout);
    return icons;
  }

  private HashedCopy? CopyToSpool(Stream stream, string tempRoot, LayoutWork work)
  {
    if (Volatile.Read(ref work.PendingHashes) == 0)
    {
      return null;
    }

    string path = Path.Combine(tempRoot, Guid.NewGuid().ToString("n"));
    try
    {
      using SHA256 sha = SHA256.Create();
      using (FileStream output = File.Create(path))
      {
        byte[] buffer = new byte[128 * 1024];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
          sha.TransformBlock(buffer, 0, read, null, 0);
          output.Write(buffer, 0, read);
        }

        sha.TransformFinalBlock([], 0, 0);
      }

      string hash = Convert.ToHexString(sha.Hash!).ToLowerInvariant();
      return new HashedCopy(hash, path);
    }
    catch
    {
      TryDelete(path);
      throw;
    }
  }

  private static int Place(string layout, string hash, string spool, LayoutWork work)
  {
    if (!work.Pending.TryGetValue(hash, out List<InventoryEntry>? entries))
    {
      return 0;
    }

    foreach (InventoryEntry entry in entries)
    {
      WritePayload(layout, entry.RelativePath, spool);
    }

    int count = entries.Count;
    work.Pending.Remove(hash);
    Interlocked.Decrement(ref work.PendingHashes);
    return count;
  }

  private static void RemoveEntry(LayoutWork work, InventoryEntry entry)
  {
    if (!work.Pending.TryGetValue(entry.Sha256, out List<InventoryEntry>? list))
    {
      return;
    }

    list.Remove(entry);
    if (list.Count == 0)
    {
      work.Pending.Remove(entry.Sha256);
      Interlocked.Decrement(ref work.PendingHashes);
    }
  }

  private static byte[]? CreatedContent(InventoryEntry entry)
  {
    foreach (CreatedFiles.CreatedFile file in CreatedFiles.Files)
    {
      if (file.Size == entry.Size && file.Sha256.Equals(entry.Sha256, StringComparison.OrdinalIgnoreCase))
      {
        return file.Content;
      }
    }

    return null;
  }

  private static void WritePayload(string layout, string relativePath, string sourcePath)
  {
    string destination = VfsPath(layout, relativePath);
    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
    if (!NeedsInstalledText(relativePath))
    {
      File.Copy(sourcePath, destination, overwrite: true);
      return;
    }

    byte[] bytes = File.ReadAllBytes(sourcePath);
    string text = Encoding.Latin1.GetString(bytes);
    string updated = InstalledIniText.Apply(relativePath, text);
    File.WriteAllBytes(destination, Encoding.Latin1.GetBytes(updated));
  }

  private static void WriteBytes(string layout, string relativePath, byte[] content)
  {
    string destination = VfsPath(layout, relativePath);
    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
    File.WriteAllBytes(destination, content);
  }

  private static string VfsPath(string layout, string relativePath)
  {
    string trimmed = relativePath.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
    return Path.Combine(layout, "VFS", trimmed);
  }

  private static bool IsRoseIni(string relativePath)
  {
    return relativePath.Replace('\\', '/').EndsWith("/vmodeler/ROSE.INI", StringComparison.OrdinalIgnoreCase);
  }

  private static bool NeedsInstalledText(string relativePath)
  {
    string normalized = relativePath.Replace('\\', '/');
    if (IsRoseIni(normalized))
    {
      return true;
    }

    return normalized.EndsWith("/VSS/srcsafe.ini", StringComparison.OrdinalIgnoreCase)
      && normalized.Contains("/template/", StringComparison.OrdinalIgnoreCase) == false;
  }

  private static void CopyStream(Stream stream, string destination)
  {
    using (stream)
    {
      using FileStream output = File.Create(destination);
      stream.CopyTo(output);
    }
  }

  private static void CopyPsf(string sourceDirectory, string layout)
  {
    foreach (string name in PsfFileNames)
    {
      if (!File.Exists(Path.Combine(sourceDirectory, name)))
      {
        return;
      }
    }

    foreach (string name in PsfFileNames)
    {
      File.Copy(Path.Combine(sourceDirectory, name), Path.Combine(layout, name), overwrite: true);
    }
  }

  private static IEnumerable<string> AssetNames(string manifest)
  {
    HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
    foreach (Match match in Regex.Matches(manifest, @"Assets[\\/]([^""\\/]+\.png)", RegexOptions.IgnoreCase))
    {
      names.Add(match.Groups[1].Value);
    }

    return names;
  }

  private static List<InventoryEntry> MissingRequired(LayoutWork work)
  {
    List<InventoryEntry> missing = [];
    foreach (List<InventoryEntry> list in work.Pending.Values)
    {
      foreach (InventoryEntry entry in list)
      {
        if (entry.Required)
        {
          missing.Add(entry);
        }
      }
    }

    missing.Sort((left, right) => string.Compare(left.RelativePath, right.RelativePath, StringComparison.OrdinalIgnoreCase));
    return missing;
  }

  private static List<string> MissingManifestFiles(string layout)
  {
    string manifest = File.ReadAllText(Path.Combine(layout, "AppxManifest.xml"));
    List<string> missing = [];
    foreach (Match match in Regex.Matches(manifest, @"(?:Executable|Logo)=""([^""]+)"""))
    {
      string relative = match.Groups[1].Value.Replace('/', '\\');
      if (relative.Contains(':') || relative.StartsWith("http", StringComparison.OrdinalIgnoreCase))
      {
        continue;
      }

      if (!File.Exists(Path.Combine(layout, relative)))
      {
        missing.Add(relative);
      }
    }

    foreach (Match match in Regex.Matches(manifest, @">\s*(Assets[\\/][^<]+\.png)\s*<", RegexOptions.IgnoreCase))
    {
      string relative = match.Groups[1].Value.Replace('/', '\\');
      if (!File.Exists(Path.Combine(layout, relative)) && !missing.Contains(relative, StringComparer.OrdinalIgnoreCase))
      {
        missing.Add(relative);
      }
    }

    return missing;
  }

  private static string Pack(string output, string layout, IProgress<PackageProgress>? progress)
  {
    string makeappx = SdkPackagingTools.MakeAppx();
    if (!File.Exists(makeappx))
    {
      throw new InvalidOperationException("makeappx.exe was not found beside the app.");
    }

    string package = Path.Combine(output, "VisualStudio6Enterprise.msix");
    if (File.Exists(package))
    {
      File.Delete(package);
    }

    Report(progress, "makeappx pack", headline: true);
    (int code, string stdout, string stderr) = Run(makeappx, ["pack", "/d", layout, "/p", package, "/o"], progress);
    if (code != 0)
    {
      throw new InvalidOperationException($"makeappx failed ({code}). {Tail(stderr + stdout)}");
    }

    return package;
  }

  private static bool RemoveLayout(string layout, IProgress<PackageProgress>? progress)
  {
    Report(progress, "Removing the layout folder.", headline: true);
    try
    {
      DeleteTree(layout);

      Report(progress, "Removed the layout folder.", headline: true);
      return true;
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
      Report(progress, $"The layout folder is still at {layout}. {ex.Message}", isError: true, headline: true);
      return false;
    }
  }

  private static void DeleteTree(string path)
  {
    DirectoryInfo directory = new(path);
    if (!directory.Exists)
    {
      return;
    }

    foreach (FileInfo file in directory.EnumerateFiles("*", SearchOption.AllDirectories))
    {
      if (file.IsReadOnly)
      {
        file.IsReadOnly = false;
      }
    }

    directory.Delete(recursive: true);
  }

  private static void Sign(string package, string pfxPath, string? password, IProgress<PackageProgress>? progress)
  {
    string signtool = SdkPackagingTools.SignTool();
    if (!File.Exists(signtool))
    {
      throw new InvalidOperationException("signtool.exe was not found beside the app.");
    }

    List<string> arguments = ["sign", "/fd", "SHA256", "/f", pfxPath];
    if (password is not null)
    {
      arguments.Add("/p");
      arguments.Add(password);
    }

    arguments.Add(package);
    Report(progress, "signtool sign", headline: true);
    (int code, string stdout, string stderr) = Run(signtool, arguments, progress);
    if (code != 0)
    {
      throw new InvalidOperationException($"signtool failed ({code}). {Tail(stderr + stdout)}");
    }
  }

  private static (int Code, string Stdout, string Stderr) Run(string fileName, IReadOnlyList<string> arguments, IProgress<PackageProgress>? progress)
  {
    ProcessStartInfo info = new()
    {
      FileName = fileName,
      UseShellExecute = false,
      RedirectStandardOutput = true,
      RedirectStandardError = true,
      CreateNoWindow = true,
    };
    foreach (string argument in arguments)
    {
      info.ArgumentList.Add(argument);
    }

    string tool = Path.GetFileNameWithoutExtension(fileName);
    StringBuilder stdout = new();
    StringBuilder stderr = new();
    using Process process = new() { StartInfo = info };
    process.OutputDataReceived += (_, e) => CaptureToolLine(stdout, e.Data, tool, progress);
    process.ErrorDataReceived += (_, e) => CaptureToolLine(stderr, e.Data, tool, progress);
    if (!process.Start())
    {
      throw new InvalidOperationException($"Could not start {Path.GetFileName(fileName)}.");
    }

    process.BeginOutputReadLine();
    process.BeginErrorReadLine();
    process.WaitForExit();
    return (process.ExitCode, stdout.ToString(), stderr.ToString());
  }

  private static void CaptureToolLine(StringBuilder buffer, string? data, string tool, IProgress<PackageProgress>? progress)
  {
    if (string.IsNullOrEmpty(data))
    {
      return;
    }

    buffer.AppendLine(data);
    foreach (string part in data.Split('\r', StringSplitOptions.RemoveEmptyEntries))
    {
      string line = part.Trim();
      if (line.Length == 0)
      {
        continue;
      }

      if (line.Length > 2000)
      {
        line = line[..2000];
      }

      bool isError = line.Contains("error", StringComparison.OrdinalIgnoreCase)
        || line.Contains("failed", StringComparison.OrdinalIgnoreCase);
      progress?.Report(new PackageProgress($"{tool}: {line}", isError));
    }
  }

  private static void NoteReading(IProgress<PackageProgress>? progress, object gate, long[] lastReport, string text, bool force)
  {
    lock (gate)
    {
      long now = Environment.TickCount64;
      if (!force && now - lastReport[0] < 400)
      {
        return;
      }

      lastReport[0] = now;
    }

    Report(progress, text);
  }

  private static void Report(IProgress<PackageProgress>? progress, string text, bool isError = false, bool headline = false)
  {
    if (string.IsNullOrWhiteSpace(text))
    {
      return;
    }

    progress?.Report(new PackageProgress(text, isError, headline));
  }

  private static string Describe(string layout, string? package, bool signed, int written, IReadOnlyList<InventoryEntry> missing, IReadOnlyList<string> manifestGaps, PackageIcons.Result icons, bool layoutRemoved)
  {
    string message = layoutRemoved
      ? $"Laid out {written:N0} files."
      : $"Laid out {written:N0} files in {layout}.";
    if (icons.FromPrograms > 0 && icons.KeptLogo > 0)
    {
      message += $" Tile images were taken from the program icons. {icons.KeptLogo:N0} kept the SixPack logo.";
    }
    else if (icons.FromPrograms > 0)
    {
      message += " Tile images were taken from the program icons.";
    }
    else
    {
      message += " Tile images use the SixPack logo.";
    }
    if (missing.Count > 0)
    {
      message += $" {missing.Count:N0} required files are still missing, so the package was not packed.";
    }
    else if (manifestGaps.Count > 0)
    {
      string sample = string.Join(", ", manifestGaps.Take(3));
      message += $" The manifest still names {manifestGaps.Count:N0} files that are not in the layout ({sample}), so the package was not packed.";
    }
    else if (package is not null && signed)
    {
      message += $" Signed {package}.";
    }
    else if (package is not null)
    {
      message += $" Packed {package}. Add a certificate to sign it.";
    }

    if (layoutRemoved)
    {
      message += " Removed the layout folder.";
    }

    return message;
  }

  private static string Tail(string text)
  {
    text = text.Trim();
    if (text.Length <= 1200)
    {
      return text;
    }

    return text[^1200..];
  }

  private static void TryDelete(string path)
  {
    try
    {
      if (File.Exists(path))
      {
        File.Delete(path);
      }
    }
    catch (IOException)
    {
    }
  }

  private sealed class LayoutWork
  {
    public Dictionary<string, List<InventoryEntry>> Pending { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int Written;

    public int PendingHashes;
  }

  private sealed record HashedCopy(string Hash, string Path);
}
