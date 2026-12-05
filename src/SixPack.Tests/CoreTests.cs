using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using SixPack.Core.Certificates;
using SixPack.Core.Hashing;
using SixPack.Core.Inventory;
using SixPack.Core.Matching;
using SixPack.Core.Sources;
using SixPack.Sources.SevenZip;

namespace SixPack.Tests;

public class CoreTests
{
  [Fact]
  public void Catalog_lists_decoded_vfs_paths()
  {
    CatalogInventory inventory = new();
    Assert.True(inventory.IsPublished);
    Assert.Contains("Visual Studio 6", inventory.Name, StringComparison.Ordinal);
    Assert.Contains(inventory.Entries, entry => entry.RelativePath.Contains("Microsoft Visual Studio", StringComparison.Ordinal));
    Assert.Contains(inventory.Entries, entry => entry.RelativePath == "ProgramFilesX86/Microsoft Visual Studio/Common/Tools/VS-Ent98/VANALYZR/VAPROG/VAIDS.H"
      && entry.Sha256 == "bda8885d80f2edf5c4cbfe05d1a110877e26904d131a980bdbaf0010978b2ffa"
      && entry.Size == 6186
      && entry.Required);
    Assert.Contains(inventory.Entries, entry => entry.RelativePath.StartsWith("Common Programs/", StringComparison.Ordinal) && !entry.Required);
    Assert.DoesNotContain(inventory.Entries, entry => entry.RelativePath.Contains("%20", StringComparison.Ordinal));
    Assert.DoesNotContain(inventory.Entries, entry => entry.RelativePath.Contains('\\'));
    Assert.All(inventory.Entries, entry => Assert.Equal(64, entry.Sha256.Length));
  }

  [Fact]
  public void Sha256_hashes_known_vector()
  {
    Sha256FileHasher hasher = new();
    using (MemoryStream stream = new(System.Text.Encoding.ASCII.GetBytes("abc")))
    {
      Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", hasher.Hash(stream));
    }
  }

  [Fact]
  public void Match_without_inventory_does_not_open_sources()
  {
    MatchService match = new(new UnusedOpener(), new Sha256FileHasher(), new UnpublishedInventory());
    MatchResult result = match.Match(["C:\\missing"]);
    Assert.False(result.InventoryPublished);
    Assert.Contains("not published", result.Message, StringComparison.OrdinalIgnoreCase);
  }

  [Fact]
  public void Match_compares_a_folder_by_hash()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-match-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(root);
    try
    {
      File.WriteAllText(Path.Combine(root, "hello.txt"), "abc");
      File.WriteAllText(Path.Combine(root, "extra.txt"), "nope");
      MemoryInventory inventory = new(
      [
        new InventoryEntry("hello.txt", "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", 3, true),
        new InventoryEntry("missing.txt", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", 1, true),
      ]);
      MatchService match = new(new SevenZipSourceOpener(), new Sha256FileHasher(), inventory);
      MatchResult result = match.Match([root]);
      Assert.True(result.InventoryPublished);
      Assert.Equal(1, result.FoundRequiredCount);
      Assert.Contains(result.Missing, entry => entry.RelativePath == "missing.txt");
      Assert.Contains("extra.txt", result.Unexpected);
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void Certificate_round_trip_writes_pfx_cer_and_password()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-cert-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(root);
    try
    {
      CertificateService service = new();
      Assert.False(service.IsValidSubject("SixPack"));
      Assert.Throws<InvalidOperationException>(() => service.Create(new NewCertificateRequest("SixPack", "test", Path.Combine(root, "bad.pfx"), null, false)));

      string pfxPath = Path.Combine(root, "sixpack.pfx");
      CertificateInfo created = service.Create(new NewCertificateRequest("CN=SixPack Test", "SixPack test", pfxPath, null, false));
      Assert.True(File.Exists(created.PfxPath));
      Assert.True(File.Exists(created.CerPath));
      Assert.True(created.PasswordGenerated);
      Assert.True(File.Exists(created.PasswordPath));

      string password = File.ReadAllText(created.PasswordPath!).Trim();
      CertificateInfo loaded = service.Load(created.PfxPath, password);
      Assert.Contains("CN=SixPack Test", loaded.Subject, StringComparison.OrdinalIgnoreCase);
      Assert.Equal(created.Thumbprint, loaded.Thumbprint);

      using (X509Certificate2 certificate = X509CertificateLoader.LoadPkcs12FromFile(created.PfxPath, password))
      {
        Assert.True(certificate.HasPrivateKey);
      }
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void SevenZip_lists_a_zip_and_reads_an_entry()
  {
    string dll = Path.Combine(AppContext.BaseDirectory, "x64", "7z.dll");
    Assert.True(File.Exists(dll));
    Assert.Equal("26.06", System.Diagnostics.FileVersionInfo.GetVersionInfo(dll).FileVersion);

    string root = Path.Combine(Path.GetTempPath(), "sixpack-zip-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(root);
    string zipPath = Path.Combine(root, "sample.zip");
    try
    {
      using (FileStream stream = File.Create(zipPath))
      using (System.IO.Compression.ZipArchive zip = new(stream, System.IO.Compression.ZipArchiveMode.Create))
      {
        System.IO.Compression.ZipArchiveEntry entry = zip.CreateEntry("HELLO.TXT");
        using (Stream writer = entry.Open())
        {
          writer.Write("abc"u8);
        }
      }

      SevenZipSourceOpener opener = new();
      SourceDescription description = opener.Describe(zipPath);
      Assert.Equal(SourceKind.Archive, description.Kind);
      Assert.Equal("Zip", description.Format);
      IReadOnlyList<SourceFile> files = opener.List(zipPath);
      Assert.Contains(files, file => file.RelativePath == "HELLO.TXT");
      using (Stream read = opener.OpenRead(zipPath, "HELLO.TXT"))
      using (StreamReader reader = new(read))
      {
        Assert.Equal("abc", reader.ReadToEnd());
      }
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  private sealed class UnusedOpener : ISourceOpener
  {
    public SourceDescription Describe(string path)
    {
      throw new InvalidOperationException("Describe should not run when the catalog is unpublished.");
    }

    public IReadOnlyList<SourceFile> List(string path)
    {
      throw new InvalidOperationException("List should not run when the catalog is unpublished.");
    }

    public Stream OpenRead(string path, string relativePath)
    {
      throw new InvalidOperationException("OpenRead should not run when the catalog is unpublished.");
    }
  }

  private sealed class MemoryInventory : IInventory
  {
    public MemoryInventory(IReadOnlyList<InventoryEntry> entries)
    {
      Entries = entries;
    }

    public bool IsPublished => true;

    public IReadOnlyList<InventoryEntry> Entries { get; }
  }
}
