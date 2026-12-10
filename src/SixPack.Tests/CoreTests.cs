using System.Diagnostics;
using System.Text;
using System.Xml.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using SixPack.Core.Certificates;
using SixPack.Core.Hashing;
using SixPack.Core.Inventory;
using SixPack.Core.Matching;
using SixPack.Core.Options;
using SixPack.Core.Packaging;
using SixPack.Core.Settings;
using SixPack.Core.Sources;
using SixPack.Sources.SevenZip;

namespace SixPack.Tests;

public class CoreTests
{
  [Fact]
  public void SourceSafe_database_is_skipped_when_the_tools_are_absent()
  {
    string layout = Path.Combine(Path.GetTempPath(), "sixpack-vss-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(layout);
    try
    {
      SourceSafeDatabase.Result result = SourceSafeDatabase.TryCreate(layout);
      Assert.False(result.Ran);
      Assert.False(result.Created);
    }
    finally
    {
      Directory.Delete(layout, recursive: true);
    }
  }

  [Fact]
  public void Package_manifest_template_keeps_the_package_identity()
  {
    using Stream stream = PackageManifestTemplate.Open();
    XDocument document = XDocument.Load(stream);
    Assert.Empty(document.DescendantNodes().OfType<XComment>());
    XElement identity = document.Descendants().Single(element => element.Name.LocalName == "Identity");
    Assert.Equal("VisualStudio6Enterprise", (string?)identity.Attribute("Name"));
    Assert.Equal("CN=VS6 MSIX Dev", (string?)identity.Attribute("Publisher"));
    Assert.Equal("1.0.0.0", (string?)identity.Attribute("Version"));
    Assert.Equal("1.0.0.1", PackageVersion.Normalize("1.0.0.1"));
    Assert.Throws<ArgumentException>(() => PackageVersion.Normalize("1.0"));
    Assert.Throws<ArgumentException>(() => PackageVersion.Normalize("0.0.0.0"));
    Assert.Throws<ArgumentException>(() => PackageVersion.Normalize("1.0.0.65536"));
    Assert.Equal("x64", (string?)identity.Attribute("ProcessorArchitecture"));
    XElement publisher = document.Descendants().Single(element => element.Name.LocalName == "PublisherDisplayName");
    Assert.Equal("VS6 MSIX Dev", publisher.Value);
    Assert.Equal(31, document.Descendants().Count(element => element.Name.LocalName == "Application"));
    Assert.DoesNotContain("desktop-osft8tg", document.ToString(), StringComparison.OrdinalIgnoreCase);
    Assert.DoesNotContain("Skipped", document.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public void Package_hive_templates_omit_the_capture_machine()
  {
    AssertHive(PackageHiveTemplates.OpenRegistry(), "DevStudio");
    AssertHive(PackageHiveTemplates.OpenUser(), "DevStudio");
    AssertHive(PackageHiveTemplates.OpenUserClasses(), "Office.SharedMemory.1");
  }

  [Fact]
  public void Program_icon_round_trips_through_a_pe_resource()
  {
    byte[] dib =
    [
      40, 0, 0, 0,
      2, 0, 0, 0,
      4, 0, 0, 0,
      1, 0, 4, 0,
      0, 0, 0, 0,
      0, 0, 0, 0,
      0, 0, 0, 0,
      0, 0, 0, 0,
      2, 0, 0, 0,
      0, 0, 0, 0,
      255, 0, 0, 0,
      0, 0, 255, 0,
      0x01, 0, 0, 0,
      0x11, 0, 0, 0,
      0x00, 0, 0, 0,
      0x80, 0, 0, 0,
    ];
    LogoTiles.RgbaImage image = PeIcons.DecodeDib(dib, 2, 2)!;
    Assert.Equal(2, image.Width);
    Assert.Equal(0, image.Pixels[3]);
    Assert.Equal(255, image.Pixels[4]);
    Assert.Equal(255, image.Pixels[7]);

    string path = Path.Combine(Path.GetTempPath(), "sixpack-icon-" + Guid.NewGuid().ToString("n") + ".exe");
    try
    {
      File.WriteAllBytes(path, IconExecutable());
      IReadOnlyList<PeIcons.Group> groups = PeIcons.Read(path);
      Assert.Single(groups);
      Assert.Equal(7, groups[0].Id);
      Assert.Equal(255, groups[0].Images[0].Pixels[0]);
      Assert.Equal(0, groups[0].Images[0].Pixels[1]);
      Assert.Equal(0, groups[0].Images[0].Pixels[2]);
      Assert.Equal(255, groups[0].Images[0].Pixels[3]);
    }
    finally
    {
      if (File.Exists(path))
      {
        File.Delete(path);
      }
    }
  }

  [Fact]
  public void Hive_file_icons_point_at_the_visual_studio_programs()
  {
    string hive = Path.Combine(Path.GetTempPath(), "sixpack-icons-" + Guid.NewGuid().ToString("n") + ".dat");
    try
    {
      using (Stream stream = PackageHiveTemplates.OpenRegistry())
      using (FileStream output = File.Create(hive))
      {
        stream.CopyTo(output);
      }

      Dictionary<string, HiveFileIcons.RegisteredIcon> icons = HiveFileIcons.Read(hive);
      Assert.True(icons.TryGetValue("bas", out HiveFileIcons.RegisteredIcon bas));
      Assert.Contains("VB98", bas.LayoutRelativePath, StringComparison.OrdinalIgnoreCase);
      Assert.EndsWith("vb6.exe", bas.LayoutRelativePath, StringComparison.OrdinalIgnoreCase);
      Assert.Equal(8, bas.Selector);
      Assert.False(bas.ResourceId);
      Assert.True(icons.TryGetValue("cpp", out HiveFileIcons.RegisteredIcon cpp));
      Assert.Contains("msdev.exe", cpp.LayoutRelativePath, StringComparison.OrdinalIgnoreCase);
      Assert.Equal(20209, cpp.Selector);
      Assert.True(cpp.ResourceId);
    }
    finally
    {
      if (File.Exists(hive))
      {
        File.Delete(hive);
      }
    }
  }

  [Fact]
  public void Package_icons_use_the_program_icon_and_keep_the_store_logo()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-tiles-" + Guid.NewGuid().ToString("n"));
    string layout = Path.Combine(root, "layout");
    string psf = Path.Combine(root, "psf");
    Directory.CreateDirectory(Path.Combine(layout, "VFS"));
    Directory.CreateDirectory(psf);
    try
    {
      File.WriteAllBytes(Path.Combine(layout, "VFS", "app.exe"), IconExecutable());
      File.WriteAllText(Path.Combine(psf, "config.json"), """
        { "applications": [ { "id": "VBSix", "executable": "VFS\\app.exe" } ] }
        """);
      string manifestPath = Path.Combine(layout, "AppxManifest.xml");
      File.WriteAllText(manifestPath, """
        <Package>
          <Properties><Logo>Assets\StoreLogo.png</Logo></Properties>
          <Applications>
            <Application Id="VBSix" Executable="PsfLauncher32.exe">
              <VisualElements Square44x44Logo="Assets\VBSix-Square44x44Logo.png" Square150x150Logo="Assets\VBSix-Square150x150Logo.png">
                <DefaultTile Wide310x150Logo="Assets\VBSix-Wide310x150Logo.png" />
              </VisualElements>
            </Application>
          </Applications>
        </Package>
        """);
      using (Stream logo = LogoTiles.Open())
      {
        LogoTiles.WriteAssets(Path.Combine(layout, "Assets"), logo, ["StoreLogo.png", "VBSix-Square44x44Logo.png", "VBSix-Square150x150Logo.png", "VBSix-Wide310x150Logo.png"]);
      }

      PackageIcons.Result result = PackageIcons.Replace(layout, manifestPath, psf);
      Assert.Equal(3, result.FromPrograms);
      Assert.Equal(0, result.KeptLogo);
      LogoTiles.RgbaImage tile = LogoTiles.Decode(File.ReadAllBytes(Path.Combine(layout, "Assets", "VBSix-Square44x44Logo.png")));
      Assert.Equal(44, tile.Width);
      Assert.Equal(255, tile.Pixels[0]);
      Assert.Equal(0, tile.Pixels[1]);
      LogoTiles.RgbaImage wide = LogoTiles.Decode(File.ReadAllBytes(Path.Combine(layout, "Assets", "VBSix-Wide310x150Logo.png")));
      Assert.Equal(310, wide.Width);
      Assert.Equal(150, wide.Height);
      Assert.Equal(0, wide.Pixels[3]);
      LogoTiles.RgbaImage store = LogoTiles.Decode(File.ReadAllBytes(Path.Combine(layout, "Assets", "StoreLogo.png")));
      Assert.Equal(50, store.Width);
      Assert.NotEqual(255, store.Pixels[0]);
    }
    finally
    {
      if (Directory.Exists(root))
      {
        Directory.Delete(root, recursive: true);
      }
    }
  }

  [Fact]
  public void Package_icons_borrow_the_shortcut_icon_when_the_program_has_none()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-tiles-" + Guid.NewGuid().ToString("n"));
    string layout = Path.Combine(root, "layout");
    string iconDirectory = Path.Combine(layout, "VFS", "ProgramFilesX86", "Microsoft Visual Studio", "Common", "VSS", "win32");
    Directory.CreateDirectory(iconDirectory);
    Directory.CreateDirectory(Path.Combine(layout, "VFS", "Common Programs", "Visual Studio 6"));
    try
    {
      File.WriteAllBytes(Path.Combine(layout, "VFS", "ANALYZE.exe"), Encoding.ASCII.GetBytes("MZ"));
      File.WriteAllBytes(Path.Combine(iconDirectory, "ssadmin.exe"), TwoIconExecutable());
      File.WriteAllBytes(
        Path.Combine(layout, "VFS", "Common Programs", "Visual Studio 6", "Analyze VSS DB.lnk"),
        Shortcut(@"C:\Program Files (x86)\Microsoft Visual Studio\Common\VSS\win32\ssadmin.exe", 1));
      string manifestPath = Path.Combine(layout, "AppxManifest.xml");
      File.WriteAllText(manifestPath, """
        <Package>
          <Applications>
            <Application Id="ANALYZE00" Executable="VFS\ANALYZE.exe">
              <VisualElements DisplayName="Analyze VSS DB" Square44x44Logo="Assets\ANALYZE00-Square44x44Logo.png" />
            </Application>
          </Applications>
        </Package>
        """);
      using (Stream logo = LogoTiles.Open())
      {
        LogoTiles.WriteAssets(Path.Combine(layout, "Assets"), logo, ["ANALYZE00-Square44x44Logo.png"]);
      }

      PackageIcons.Result result = PackageIcons.Replace(layout, manifestPath, psfDirectory: null);
      Assert.Equal(1, result.FromPrograms);
      Assert.Equal(0, result.KeptLogo);
      LogoTiles.RgbaImage tile = LogoTiles.Decode(File.ReadAllBytes(Path.Combine(layout, "Assets", "ANALYZE00-Square44x44Logo.png")));
      Assert.Equal(0, tile.Pixels[0]);
      Assert.Equal(255, tile.Pixels[1]);
    }
    finally
    {
      if (Directory.Exists(root))
      {
        Directory.Delete(root, recursive: true);
      }
    }
  }

  [Fact]
  public void Package_icons_use_the_second_ssadmin_icon_for_analyze()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-analyze-" + Guid.NewGuid().ToString("n"));
    string layout = Path.Combine(root, "layout");
    string directory = Path.Combine(layout, "VFS", "ProgramFilesX86", "Microsoft Visual Studio", "Common", "VSS", "win32");
    Directory.CreateDirectory(directory);
    try
    {
      File.WriteAllBytes(Path.Combine(directory, "ANALYZE.exe"), Encoding.ASCII.GetBytes("MZ"));
      File.WriteAllBytes(Path.Combine(directory, "SSADMIN.exe"), TwoIconExecutable());
      string manifestPath = Path.Combine(layout, "AppxManifest.xml");
      File.WriteAllText(manifestPath, """
        <Package>
          <Applications>
            <Application Id="ANALYZE" Executable="VFS\ProgramFilesX86\Microsoft Visual Studio\Common\VSS\win32\ANALYZE.exe">
              <VisualElements DisplayName="Analyze &amp; Fix VSS DB" Square44x44Logo="Assets\ANALYZE-Square44x44Logo.png" />
            </Application>
          </Applications>
        </Package>
        """);
      using (Stream logo = LogoTiles.Open())
      {
        LogoTiles.WriteAssets(Path.Combine(layout, "Assets"), logo, ["ANALYZE-Square44x44Logo.png"]);
      }

      PackageIcons.Result result = PackageIcons.Replace(layout, manifestPath, psfDirectory: null);
      Assert.Equal(1, result.FromPrograms);
      Assert.Equal(0, result.KeptLogo);
      LogoTiles.RgbaImage tile = LogoTiles.Decode(File.ReadAllBytes(Path.Combine(layout, "Assets", "ANALYZE-Square44x44Logo.png")));
      Assert.Equal(0, tile.Pixels[0]);
      Assert.Equal(255, tile.Pixels[1]);
    }
    finally
    {
      if (Directory.Exists(root))
      {
        Directory.Delete(root, recursive: true);
      }
    }
  }

  private static byte[] Shortcut(string iconPath, int iconIndex)
  {
    byte[] icon = Encoding.Unicode.GetBytes(iconPath);
    byte[] file = new byte[0x4C + 2 + icon.Length];
    WriteLe(file, 0, 0x4C, 4);
    WriteLe(file, 0x14, 0xC0, 4);
    WriteLe(file, 0x38, iconIndex, 4);
    WriteLe(file, 0x4C, iconPath.Length, 2);
    icon.CopyTo(file, 0x4E);
    return file;
  }

  private static byte[] TwoIconExecutable()
  {
    byte[] red = IconDib(red: 255, green: 0);
    byte[] green = IconDib(red: 0, green: 255);
    byte[] firstGroup = IconGroup(1);
    byte[] secondGroup = IconGroup(2);
    byte[] blob = new byte[424];
    WriteDirectory(blob, 0, 0, 2);
    WriteEntry(blob, 16, 3, 32, subdirectory: true);
    WriteEntry(blob, 24, 14, 112, subdirectory: true);
    WriteDirectory(blob, 32, 0, 2);
    WriteEntry(blob, 48, 1, 64, subdirectory: true);
    WriteEntry(blob, 56, 2, 88, subdirectory: true);
    WriteDirectory(blob, 64, 0, 1);
    WriteEntry(blob, 80, 0x0409, 192, subdirectory: false);
    WriteDirectory(blob, 88, 0, 1);
    WriteEntry(blob, 104, 0x0409, 208, subdirectory: false);
    WriteDirectory(blob, 112, 0, 2);
    WriteEntry(blob, 128, 1, 144, subdirectory: true);
    WriteEntry(blob, 136, 2, 168, subdirectory: true);
    WriteDirectory(blob, 144, 0, 1);
    WriteEntry(blob, 160, 0x0409, 224, subdirectory: false);
    WriteDirectory(blob, 168, 0, 1);
    WriteEntry(blob, 184, 0x0409, 240, subdirectory: false);
    WriteLe(blob, 192, 0x1000 + 296, 4);
    WriteLe(blob, 196, red.Length, 4);
    WriteLe(blob, 208, 0x1000 + 360, 4);
    WriteLe(blob, 212, green.Length, 4);
    WriteLe(blob, 224, 0x1000 + 256, 4);
    WriteLe(blob, 228, firstGroup.Length, 4);
    WriteLe(blob, 240, 0x1000 + 276, 4);
    WriteLe(blob, 244, secondGroup.Length, 4);
    firstGroup.CopyTo(blob, 256);
    secondGroup.CopyTo(blob, 276);
    red.CopyTo(blob, 296);
    green.CopyTo(blob, 360);

    byte[] file = new byte[0x400];
    file[0] = (byte)'M';
    file[1] = (byte)'Z';
    WriteLe(file, 0x3C, 0x80, 4);
    WriteLe(file, 0x80, 0x00004550, 4);
    WriteLe(file, 0x84, 0x014C, 2);
    WriteLe(file, 0x86, 1, 2);
    WriteLe(file, 0x94, 0xE0, 2);
    WriteLe(file, 0x98, 0x10B, 2);
    WriteLe(file, 0xB4, 0x1000, 4);
    WriteLe(file, 0xB8, 0x200, 4);
    WriteLe(file, 0xD0, 0x2000, 4);
    WriteLe(file, 0xD4, 0x200, 4);
    WriteLe(file, 0xDC, 3, 2);
    WriteLe(file, 0xF4, 16, 4);
    WriteLe(file, 0x108, 0x1000, 4);
    WriteLe(file, 0x10C, blob.Length, 4);
    byte[] name = Encoding.ASCII.GetBytes(".rsrc");
    name.CopyTo(file, 0x178);
    WriteLe(file, 0x180, blob.Length, 4);
    WriteLe(file, 0x184, 0x1000, 4);
    WriteLe(file, 0x188, 0x200, 4);
    WriteLe(file, 0x18C, 0x200, 4);
    blob.CopyTo(file, 0x200);
    return file;
  }

  private static byte[] IconDib(int red, int green)
  {
    byte[] dib = new byte[64];
    WriteLe(dib, 0, 40, 4);
    WriteLe(dib, 4, 2, 4);
    WriteLe(dib, 8, 4, 4);
    WriteLe(dib, 12, 1, 2);
    WriteLe(dib, 14, 32, 2);
    dib[48] = 0;
    dib[49] = (byte)green;
    dib[50] = (byte)red;
    dib[51] = 255;
    dib[52] = 0;
    dib[53] = (byte)green;
    dib[54] = (byte)red;
    dib[55] = 255;
    return dib;
  }

  private static byte[] IconGroup(int id)
  {
    byte[] group = new byte[20];
    WriteLe(group, 2, 1, 2);
    WriteLe(group, 4, 1, 2);
    group[6] = 2;
    group[7] = 2;
    WriteLe(group, 10, 1, 2);
    WriteLe(group, 12, 32, 2);
    WriteLe(group, 14, 64, 4);
    WriteLe(group, 18, id, 2);
    return group;
  }

  private static byte[] IconExecutable()
  {
    byte[] dib = new byte[64];
    WriteLe(dib, 0, 40, 4);
    WriteLe(dib, 4, 2, 4);
    WriteLe(dib, 8, 4, 4);
    WriteLe(dib, 12, 1, 2);
    WriteLe(dib, 14, 32, 2);
    int xor = 40;
    dib[xor + 8] = 0;
    dib[xor + 9] = 0;
    dib[xor + 10] = 255;
    dib[xor + 11] = 255;
    dib[xor + 12] = 0;
    dib[xor + 13] = 0;
    dib[xor + 14] = 255;
    dib[xor + 15] = 255;

    byte[] group = new byte[20];
    WriteLe(group, 2, 1, 2);
    WriteLe(group, 4, 1, 2);
    group[6] = 2;
    group[7] = 2;
    WriteLe(group, 10, 1, 2);
    WriteLe(group, 12, 32, 2);
    WriteLe(group, 14, 64, 4);
    WriteLe(group, 18, 1, 2);

    byte[] blob = new byte[244];
    WriteDirectory(blob, 0, 0, 2);
    WriteEntry(blob, 16, 3, 32, subdirectory: true);
    WriteEntry(blob, 24, 14, 56, subdirectory: true);
    WriteDirectory(blob, 32, 0, 1);
    WriteEntry(blob, 48, 1, 80, subdirectory: true);
    WriteDirectory(blob, 56, 0, 1);
    WriteEntry(blob, 72, 7, 104, subdirectory: true);
    WriteDirectory(blob, 80, 0, 1);
    WriteEntry(blob, 96, 0x0409, 128, subdirectory: false);
    WriteDirectory(blob, 104, 0, 1);
    WriteEntry(blob, 120, 0x0409, 144, subdirectory: false);
    WriteLe(blob, 128, 0x1000 + 180, 4);
    WriteLe(blob, 132, dib.Length, 4);
    WriteLe(blob, 144, 0x1000 + 160, 4);
    WriteLe(blob, 148, group.Length, 4);
    group.CopyTo(blob, 160);
    dib.CopyTo(blob, 180);

    byte[] file = new byte[0x400];
    file[0] = (byte)'M';
    file[1] = (byte)'Z';
    WriteLe(file, 0x3C, 0x80, 4);
    WriteLe(file, 0x80, 0x00004550, 4);
    WriteLe(file, 0x84, 0x014C, 2);
    WriteLe(file, 0x86, 1, 2);
    WriteLe(file, 0x94, 0xE0, 2);
    WriteLe(file, 0x98, 0x10B, 2);
    WriteLe(file, 0xB4, 0x1000, 4);
    WriteLe(file, 0xB8, 0x200, 4);
    WriteLe(file, 0xD0, 0x2000, 4);
    WriteLe(file, 0xD4, 0x200, 4);
    WriteLe(file, 0xDC, 3, 2);
    WriteLe(file, 0xF4, 16, 4);
    WriteLe(file, 0x108, 0x1000, 4);
    WriteLe(file, 0x10C, blob.Length, 4);
    byte[] name = System.Text.Encoding.ASCII.GetBytes(".rsrc");
    name.CopyTo(file, 0x178);
    WriteLe(file, 0x180, blob.Length, 4);
    WriteLe(file, 0x184, 0x1000, 4);
    WriteLe(file, 0x188, 0x200, 4);
    WriteLe(file, 0x18C, 0x200, 4);
    blob.CopyTo(file, 0x200);
    return file;
  }

  private static void WriteDirectory(byte[] file, int offset, int named, int ids)
  {
    WriteLe(file, offset + 12, named, 2);
    WriteLe(file, offset + 14, ids, 2);
  }

  private static void WriteEntry(byte[] file, int offset, int id, int target, bool subdirectory)
  {
    WriteLe(file, offset, id, 4);
    WriteLe(file, offset + 4, subdirectory ? target | int.MinValue : target, 4);
  }

  private static void WriteLe(byte[] file, int offset, int value, int size)
  {
    for (int index = 0; index < size; index++)
    {
      file[offset + index] = (byte)(value >> (8 * index));
    }
  }

  [Fact]
  public void Package_builder_lays_out_a_match_and_skips_packing_when_files_are_missing()
  {
    string source = Path.Combine(Path.GetTempPath(), "sixpack-layout-src-" + Guid.NewGuid().ToString("n"));
    string output = Path.Combine(Path.GetTempPath(), "sixpack-layout-out-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(source);
    try
    {
      string rose = "TimeStampLog=Yes\r\nOther=1\r\n";
      byte[] roseBytes = Encoding.ASCII.GetBytes(rose);
      File.WriteAllBytes(Path.Combine(source, "rose.ini"), roseBytes);
      File.WriteAllBytes(Path.Combine(source, "hello.txt"), Encoding.ASCII.GetBytes("abc"));
      string roseHash;
      using (MemoryStream stream = new(roseBytes))
      {
        roseHash = new Sha256FileHasher().Hash(stream);
      }

      CreatedFiles.CreatedFile mdm = CreatedFiles.Files.Single(file => file.Name == "mdm.ini");
      MemoryInventory inventory = new(
      [
        new InventoryEntry("a/one.txt", "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", 3, true),
        new InventoryEntry("b/two.txt", "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", 3, true),
        new InventoryEntry("ProgramFilesX86/Microsoft Visual Studio/Common/Tools/VS-Ent98/vmodeler/ROSE.INI", roseHash, roseBytes.Length, true),
        new InventoryEntry("SixPack/ROSE.INI", roseHash, roseBytes.Length, false),
        new InventoryEntry("Windows/mdm.ini", mdm.Sha256, mdm.Size, true),
        new InventoryEntry("Windows/ddcerr.log", EmptyFiles.Sha256, 0, true),
        new InventoryEntry("missing.txt", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", 1, true),
      ]);
      PackageBuilder builder = new(new SevenZipSourceOpener(), new Sha256FileHasher(), inventory);
      PackageBuildResult result = builder.Build(new PackageBuildRequest([source], output, "CN=Layout Test", Version: "2.0.0.0"));
      string layout = result.LayoutDirectory;
      Assert.Equal("abc", Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine(layout, "VFS", "a", "one.txt"))));
      Assert.Equal(File.ReadAllBytes(Path.Combine(layout, "VFS", "a", "one.txt")), File.ReadAllBytes(Path.Combine(layout, "VFS", "b", "two.txt")));
      string roseText = Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine(layout, "VFS", "ProgramFilesX86", "Microsoft Visual Studio", "Common", "Tools", "VS-Ent98", "vmodeler", "ROSE.INI")));
      Assert.Contains("VisibilityAsIcons=Yes", roseText, StringComparison.Ordinal);
      Assert.Contains("Other=1", roseText, StringComparison.Ordinal);
      Assert.Equal(roseBytes, File.ReadAllBytes(Path.Combine(layout, "VFS", "SixPack", "ROSE.INI")));
      Assert.Equal(mdm.Content, File.ReadAllBytes(Path.Combine(layout, "VFS", "Windows", "mdm.ini")));
      Assert.Empty(File.ReadAllBytes(Path.Combine(layout, "VFS", "Windows", "ddcerr.log")));
      Assert.Null(result.PackagePath);
      Assert.Contains("still missing", result.Message, StringComparison.OrdinalIgnoreCase);
      Assert.False(File.Exists(Path.Combine(output, "VisualStudio6Enterprise.msix")));

      XDocument manifest = XDocument.Load(Path.Combine(layout, "AppxManifest.xml"));
      XElement identity = manifest.Descendants().Single(element => element.Name.LocalName == "Identity");
      Assert.Equal("CN=Layout Test", (string?)identity.Attribute("Publisher"));
      Assert.Equal("2.0.0.0", (string?)identity.Attribute("Version"));
      XElement display = manifest.Descendants().Single(element => element.Name.LocalName == "PublisherDisplayName");
      Assert.Equal("Layout Test", display.Value);
      string registryPath = Path.Combine(layout, "Registry.dat");
      byte[] registry = File.ReadAllBytes(registryPath);
      Assert.False(OptionalRegistry.ContainsKey(registryPath, @"REGISTRY\MACHINE\SOFTWARE\Classes\VB6IDEMouseWheelAddin.Connect"));
      Assert.True(OptionalRegistry.ContainsKey(registryPath, @"REGISTRY\MACHINE\SOFTWARE\Classes\.bas"));
      Assert.Equal((byte)'r', registry[0]);
      Assert.Equal((byte)'e', registry[1]);
      Assert.Equal((byte)'g', registry[2]);
      Assert.Equal((byte)'f', registry[3]);
      Assert.True(File.Exists(Path.Combine(layout, "User.dat")));
      Assert.True(File.Exists(Path.Combine(layout, "UserClasses.dat")));
      LogoTiles.RgbaImage store = LogoTiles.Decode(File.ReadAllBytes(Path.Combine(layout, "Assets", "StoreLogo.png")));
      Assert.Equal(50, store.Width);
      Assert.Equal(50, store.Height);
      string square = Directory.GetFiles(Path.Combine(layout, "Assets"), "*Square44x44Logo.png").First();
      LogoTiles.RgbaImage tile = LogoTiles.Decode(File.ReadAllBytes(square));
      Assert.Equal(44, tile.Width);
      Assert.Equal(44, tile.Height);
      string brandingPath = Path.Combine(layout, AppInstallerUx.DirectoryName, AppInstallerUx.FileName);
      byte[] branding = File.ReadAllBytes(brandingPath);
      Assert.False(branding.Length >= 3 && branding[0] == 0xEF && branding[1] == 0xBB && branding[2] == 0xBF);
      string brandingText = Encoding.UTF8.GetString(branding);
      Assert.Contains("HorizontalAlignment=\"center\"", brandingText, StringComparison.Ordinal);
      Assert.Contains("BackgroundColor=\"#071422\"", brandingText, StringComparison.Ordinal);
      Assert.Contains("AccentColor=\"#F2B544\"", brandingText, StringComparison.Ordinal);
      Assert.Contains("Assets\\AppInstallerLogo.png", brandingText, StringComparison.Ordinal);
      LogoTiles.RgbaImage installerLogo = LogoTiles.Decode(File.ReadAllBytes(Path.Combine(layout, "Assets", AppInstallerUx.LogoFileName)));
      Assert.Equal(476, installerLogo.Width);
      Assert.Equal(476, installerLogo.Height);
      if (File.Exists(Path.Combine(AppContext.BaseDirectory, "psf", "PsfLauncher32.exe")))
      {
        Assert.True(File.Exists(Path.Combine(layout, "PsfLauncher32.exe")));
        Assert.True(File.Exists(Path.Combine(layout, "config.json")));
      }

      using Stream template = PackageManifestTemplate.Open();
      XDocument original = XDocument.Load(template);
      XElement originalIdentity = original.Descendants().Single(element => element.Name.LocalName == "Identity");
      Assert.Equal("CN=VS6 MSIX Dev", (string?)originalIdentity.Attribute("Publisher"));
    }
    finally
    {
      if (Directory.Exists(source))
      {
        Directory.Delete(source, recursive: true);
      }

      if (Directory.Exists(output))
      {
        Directory.Delete(output, recursive: true);
      }
    }
  }

  private static void AssertHive(Stream stream, string requiredAscii)
  {
    using (stream)
    {
      using MemoryStream copy = new MemoryStream();
      stream.CopyTo(copy);
      byte[] data = copy.ToArray();
      Assert.True(data.Length > 8);
      Assert.Equal((byte)'r', data[0]);
      Assert.Equal((byte)'e', data[1]);
      Assert.Equal((byte)'g', data[2]);
      Assert.Equal((byte)'f', data[3]);
      Assert.True(IndexOf(data, Encoding.ASCII.GetBytes(requiredAscii)) >= 0);
      string[] absent = new[]
      {
        "DESKTOP-",
        "OSFT8TG",
        "4C6D663",
        "msixPackaging",
        "C:\\Users",
        "S-1-5-21-",
        "OneDrive",
        "FileSync",
        "FileCoAuth",
        "msjava",
        "DesktopAppInstaller",
        "50021335501584520862",
        "servicepacks",
        "EdgeMUID",
        "BagMRU"
      };
      foreach (string needle in absent)
      {
        Assert.Equal(-1, IndexOf(data, Encoding.Unicode.GetBytes(needle)));
        Assert.Equal(-1, IndexOf(data, Encoding.ASCII.GetBytes(needle)));
      }
    }
  }

  private static int IndexOf(byte[] data, byte[] pattern)
  {
    for (int i = 0; i <= data.Length - pattern.Length; i++)
    {
      bool match = true;
      for (int j = 0; j < pattern.Length; j++)
      {
        if (data[i + j] != pattern[j])
        {
          match = false;
          break;
        }
      }

      if (match)
      {
        return i;
      }
    }

    return -1;
  }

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
    Assert.Contains(inventory.Entries, entry => entry.RelativePath == "ProgramFilesX86/Microsoft Visual Studio/Common/MSDev98/Bin/IDE/DEVRES.PKG"
      && entry.Sha256 == "6db41377057bcd3544b7a42a0ca38cacd9d491dd6dc1ad3670aa489f31a9a2ca"
      && entry.Size == 1544244);
    Assert.Contains(inventory.Entries, entry => entry.RelativePath == "ProgramFilesX86/Microsoft Visual Studio/Common/MSDev98/Bin/IDE/DEVCPP.PKG"
      && entry.Sha256 == "b96287b11e332ec54d7aab00fff51cfecac31de38ab61ce453fa9065d2f29443"
      && entry.Size == 589890);
    Assert.Contains(inventory.Entries, entry => entry.RelativePath == "ProgramFilesX86/Microsoft Visual Studio/Common/MSDev98/Bin/IDE/DEVENT.PKG"
      && entry.Sha256 == "dd56187786e79b70066887cc3a396321e1f71ced25e58f57ebf41293ea7276b9"
      && entry.Size == 90164);
    Assert.Contains(inventory.Entries, entry => entry.RelativePath == "SystemX86/MSVBVM60.DLL"
      && entry.Sha256 == "898288bd3b21d0e7d5f406df2e0b69a5bbfa4f241baf29a2cdf8a3cf4d4619f2"
      && entry.Size == 1436032);
    Assert.Contains(inventory.Entries, entry => entry.RelativePath == "ProgramFilesX86/Microsoft Visual Studio/VIntDev98/bin/resources/1033/VIDWEBUI.DLL"
      && entry.Sha256 == "5bcf69cf1481b92f5dc10375b004361b9473f8b713fd8b22224e49e2237e4fe1"
      && entry.Size == 197632);
    Assert.Contains(inventory.Entries, entry => entry.RelativePath == "ProgramFilesX86/Microsoft Visual Studio/Common/Tools/VS-Ent98/vmodeler/MSVM.EXE"
      && entry.Sha256 == "21d0293f4591bb463a4e1d89142afd74e32cb2367dfb8c4f2e3e1980b9274525"
      && entry.Size == 4614656);
    Assert.Contains(inventory.Entries, entry => entry.RelativePath == "ProgramFilesX86/Microsoft Visual Studio/Common/VSS/win32/SSADMIN.EXE"
      && entry.Sha256 == "37dc9f2267522391de74fa1f13ea7bd4dae23792b4d859f30f2fba9211a2ebcd"
      && entry.Size == 19456);
    Assert.Contains(inventory.Entries, entry => entry.RelativePath == "ProgramFilesX86/Microsoft Visual Studio/Common/VSS/win32/SSEXP.EXE"
      && entry.Sha256 == "a955e2238b770fc4cd891fb540a1370f1ba48e290bcdc0e73da757b301b45ce3"
      && entry.Size == 27648);
    Assert.Contains(inventory.Entries, entry => entry.RelativePath == "ProgramFilesX86/Microsoft Visual Studio/Common/Tools/VS-Ent98/vmodeler/ROSE.INI"
      && entry.Sha256 == "89f029cd5b2196d3fdc5c753db3b56a4b4087dcc7bb6714d361db90e16a51d86"
      && entry.Size == 6063);
      Assert.Contains(inventory.Entries, entry => entry.RelativePath == "SixPack/ROSE.INI"
      && entry.Sha256 == "89f029cd5b2196d3fdc5c753db3b56a4b4087dcc7bb6714d361db90e16a51d86"
      && entry.Size == 6063
      && !entry.Required);
    Assert.Contains(inventory.Entries, entry => entry.RelativePath == PackageOptions.MouseWheel.AddedFiles[0]
      && entry.Sha256 == "dd5d0f9db6b3c1fc565551298bb39517d30406933bb37c3297705dae923eec14"
      && entry.Size == 36864
      && !entry.Required);
    Assert.Contains(inventory.Entries, entry => entry.RelativePath == "ProgramFilesX86/Microsoft Visual Studio/Common/VSS/srcsafe.ini"
      && entry.Sha256 == "905253b2e5cf9d85408e188b078c18ea09e8752a88b9ddaedfbd286d4a402669"
      && entry.Size == 1068);
    Assert.Contains(inventory.Entries, entry => entry.RelativePath == "Windows/VB.INI" && CreatedFiles.CanCreate(entry));
    Assert.Contains(inventory.Entries, entry => entry.RelativePath == "Windows/mdm.ini" && CreatedFiles.CanCreate(entry));
    Assert.Contains(inventory.Entries, entry => entry.RelativePath == "ProgramFilesX86/Microsoft Visual Studio/VC98/Bin/VCVARS32.BAT" && CreatedFiles.CanCreate(entry));
    Assert.Contains(inventory.Entries, entry => entry.RelativePath == "ProgramFilesX86/Microsoft Visual Studio/VC98/Bin/Vs6Cmd.cmd" && CreatedFiles.CanCreate(entry));
    Assert.Contains(inventory.Entries, entry => entry.RelativePath == "ProgramFilesX86/Microsoft Visual Studio/Common/VSS/Visual SourceSafe Readme.lnk" && CreatedFiles.CanCreate(entry));
    Assert.Contains(inventory.Entries, entry => entry.RelativePath == "ProgramFilesX86/Web Publish/LOGFILES/CRSWPP.LOG" && EmptyFiles.CanCreate(entry) && entry.Required);
    Assert.Contains(inventory.Entries, entry => entry.RelativePath == "ProgramFilesX86/Microsoft Visual Studio/Common/VSS/data/ddcerr.log" && EmptyFiles.CanCreate(entry) && entry.Required);
    Assert.Contains(inventory.Entries, entry => entry.RelativePath.StartsWith("Common Programs/", StringComparison.Ordinal) && !entry.Required);
    Assert.Contains(inventory.Entries, entry => EmptyFiles.CanCreate(entry) && entry.Required);
    Assert.All(inventory.Entries.Where(entry => entry.Size == 0), entry => Assert.True(EmptyFiles.CanCreate(entry)));
    Assert.DoesNotContain(inventory.Entries, entry => entry.RelativePath == "ProgramFilesX86/Microsoft Visual Studio/Common/Setup/1033/setup.stf");
    Assert.DoesNotContain(inventory.Entries, entry => entry.RelativePath == "ProgramFilesX86/Microsoft Visual Studio/Common/IDE/IDE98/resources/1033/VSMENU.CTM");
    string[] defaultDatabase =
    [
      "ProgramFilesX86/Microsoft Visual Studio/Common/VSS/data/a/aaaaaaaa",
      "ProgramFilesX86/Microsoft Visual Studio/Common/VSS/data/crcs.dat",
      "ProgramFilesX86/Microsoft Visual Studio/Common/VSS/data/names.dat",
      "ProgramFilesX86/Microsoft Visual Studio/Common/VSS/data/rights.bak",
      "ProgramFilesX86/Microsoft Visual Studio/Common/VSS/data/rights.dat",
      "ProgramFilesX86/Microsoft Visual Studio/Common/VSS/data/status.dat",
      "ProgramFilesX86/Microsoft Visual Studio/Common/VSS/data/um.dat",
      "ProgramFilesX86/Microsoft Visual Studio/Common/VSS/data/version.dat",
    ];
    Assert.All(defaultDatabase, path => Assert.DoesNotContain(inventory.Entries, entry => entry.RelativePath == path));
    Assert.DoesNotContain(inventory.Entries, entry => entry.RelativePath.Contains("%20", StringComparison.Ordinal));
    Assert.DoesNotContain(inventory.Entries, entry => entry.RelativePath.Contains('\\'));
    Assert.All(inventory.Entries, entry => Assert.Equal(64, entry.Sha256.Length));
  }

  [Fact]
  public void Missing_file_guide_names_the_download_for_known_files()
  {
    string wheel = MissingFileGuide.WhereToLook("ProgramFilesX86/Microsoft Visual Studio/VB98/VB6IDEMouseWheelAddin.dll");
    Assert.Contains("VB6MouseWheel.exe", wheel, StringComparison.Ordinal);
    Assert.Contains("837910", wheel, StringComparison.Ordinal);

    string pack = MissingFileGuide.WhereToLook("ProgramFilesX86/Microsoft Visual Studio/VC98/Include/MMINTRIN.H");
    Assert.Contains("vcpp5.exe", pack, StringComparison.Ordinal);
    string compiler = MissingFileGuide.WhereToLook("ProgramFilesX86/Microsoft Visual Studio/VC98/Bin/C2.DLL");
    Assert.Contains("vcpp5.exe", compiler, StringComparison.Ordinal);

    string control = MissingFileGuide.WhereToLook("SystemX86/mscomctl.OCX");
    Assert.Contains("KB3096896", control, StringComparison.Ordinal);
    Assert.Contains("VB60SP6-KB3096896-x86-ENU.msi", control, StringComparison.Ordinal);

    string runtime = MissingFileGuide.WhereToLook("SystemX86/MSVBVM60.DLL");
    Assert.Contains("SysWOW64", runtime, StringComparison.Ordinal);
    Assert.Contains("6.00.9848", runtime, StringComparison.Ordinal);

    string ini = MissingFileGuide.WhereToLook("Windows/VB.INI");
    Assert.Contains("SixPack writes this file", ini, StringComparison.Ordinal);

    string script = MissingFileGuide.WhereToLook("ProgramFilesX86/Microsoft Visual Studio/VC98/Bin/VCVARS32.BAT");
    Assert.Contains("SixPack writes this file", script, StringComparison.Ordinal);

    string log = MissingFileGuide.WhereToLook("ProgramFilesX86/Web Publish/LOGFILES/CRSWPP.LOG");
    Assert.Contains("empty file", log, StringComparison.Ordinal);

    string commonControls = MissingFileGuide.WhereToLook("ProgramFilesX86/Microsoft Visual Studio/Common/Tools/VB/Controls/Controls_Backup/comctl32.dll");
    Assert.Contains("Windows 10 21H2", commonControls, StringComparison.Ordinal);
    Assert.Contains("SysWOW64", commonControls, StringComparison.Ordinal);

    string header = MissingFileGuide.WhereToLook("ProgramFilesX86/Microsoft Visual Studio/VB98/VB6.EXE");
    Assert.Contains("vs6sp5.exe", header, StringComparison.Ordinal);
    Assert.Contains("Vs6sp6.exe", header, StringComparison.Ordinal);

    string export = MissingFileGuide.Export(
    [
      new InventoryEntry("ProgramFilesX86/Microsoft Visual Studio/VB98/VB6IDEMouseWheelAddin.dll", "dd5d0f9db6b3c1fc565551298bb39517d30406933bb37c3297705dae923eec14", 36864, true),
    ]);
    Assert.Contains("Internet Archive", export, StringComparison.Ordinal);
    Assert.Contains("vs6sp5.exe", export, StringComparison.Ordinal);
    Assert.Contains("dd5d0f9db6b3c1fc565551298bb39517d30406933bb37c3297705dae923eec14", export, StringComparison.Ordinal);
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
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void Match_creates_zero_length_files_instead_of_searching_for_them()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-empty-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(root);
    try
    {
      File.WriteAllBytes(Path.Combine(root, "MSCREATE.DIR"), []);
      string empty;
      using (MemoryStream stream = new())
      {
        empty = new Sha256FileHasher().Hash(stream);
      }

      Assert.Equal(EmptyFiles.Sha256, empty);
      MemoryInventory inventory = new(
      [
        new InventoryEntry("VB98/Template/MSCREATE.DIR", empty, 0, true),
        new InventoryEntry("VB98/New Query.dtq", empty, 0, true),
        new InventoryEntry("VB98/readme.txt", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", 4, true),
      ]);
      MatchService match = new(new SevenZipSourceOpener(), new Sha256FileHasher(), inventory);
      MatchResult result = match.Match([root]);
      Assert.Equal(2, result.FoundRequiredCount);
      Assert.DoesNotContain(result.Missing, entry => entry.Size == 0);
      Assert.Contains(result.Missing, entry => entry.RelativePath == "VB98/readme.txt");
      Assert.Contains("zero-length", result.Message, StringComparison.Ordinal);
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void Created_ini_text_matches_the_catalog_hash()
  {
    Sha256FileHasher hasher = new();
    foreach (CreatedFiles.CreatedFile file in CreatedFiles.Files)
    {
      Assert.True(file.Size == file.Content.Length, file.Name);
      Assert.True(file.Sha256 == hasher.Hash(new MemoryStream(file.Content)), file.Name);
      if (file.Text.Length > 0)
      {
        Assert.Equal(file.Text, System.Text.Encoding.ASCII.GetString(file.Content));
      }
    }
  }

  [Fact]
  public void Readme_shortcut_omits_the_packaging_machine()
  {
    byte[] bytes = ReadmeShortcut.Create();
    string ascii = System.Text.Encoding.ASCII.GetString(bytes);
    Assert.Contains(ReadmeShortcut.Target, ascii, StringComparison.Ordinal);
    Assert.DoesNotContain("PROGRA~2", ascii, StringComparison.Ordinal);
    Assert.DoesNotContain("MICROS~2", ascii, StringComparison.Ordinal);
    Assert.DoesNotContain("desktop-osft8tg", ascii, StringComparison.OrdinalIgnoreCase);
    Assert.DoesNotContain("S-1-5-21-1678516655-2944898213-524661087-1001", ascii, StringComparison.Ordinal);
  }

  [Fact]
  public void Match_requires_the_mouse_wheel_dll_only_when_asked()
  {
    string dllPath = PackageOptions.MouseWheel.AddedFiles[0];
    InventoryEntry dll = new(dllPath, "dd5d0f9db6b3c1fc565551298bb39517d30406933bb37c3297705dae923eec14", 36864, false);
    InventoryEntry other = new("needed.txt", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", 1, true);
    MatchService match = new(new UnusedOpener(), new Sha256FileHasher(), new MemoryInventory([dll, other]));
    MatchResult off = match.Match([]);
    Assert.Equal(1, off.RequiredCount);
    Assert.DoesNotContain(off.Missing, entry => entry.RelativePath == dllPath);
    MatchResult on = match.Match([], enabledOptions: [PackageOptions.MouseWheelId]);
    Assert.Equal(2, on.RequiredCount);
    Assert.Contains(on.Missing, entry => entry.RelativePath == dllPath && entry.Required);
    Assert.Contains(on.Missing, entry => entry.RelativePath == "needed.txt");
  }

  [Fact]
  public void Package_builder_includes_the_mouse_wheel_addin_only_when_asked()
  {
    string source = Path.Combine(Path.GetTempPath(), "sixpack-wheel-src-" + Guid.NewGuid().ToString("n"));
    string outputOff = Path.Combine(Path.GetTempPath(), "sixpack-wheel-off-" + Guid.NewGuid().ToString("n"));
    string outputOn = Path.Combine(Path.GetTempPath(), "sixpack-wheel-on-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(source);
    try
    {
      byte[] dll = Encoding.ASCII.GetBytes("wheel");
      File.WriteAllBytes(Path.Combine(source, "VB6IDEMouseWheelAddin.dll"), dll);
      string hash;
      using (MemoryStream stream = new(dll))
      {
        hash = new Sha256FileHasher().Hash(stream);
      }

      CreatedFiles.CreatedFile ini = CreatedFiles.Files.Single(file => file.Name == "VBAddin.INI");
      string iniLine = PackageOptions.MouseWheel.TextLines[0].Line;
      MemoryInventory inventory = new(
      [
        new InventoryEntry(PackageOptions.MouseWheel.AddedFiles[0], hash, dll.Length, false),
        new InventoryEntry("Windows/VBAddin.INI", ini.Sha256, ini.Size, true),
        new InventoryEntry("missing.txt", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", 1, true),
      ]);
      PackageBuilder builder = new(new SevenZipSourceOpener(), new Sha256FileHasher(), inventory);
      PackageBuildResult off = builder.Build(new PackageBuildRequest([source], outputOff, "CN=Layout Test", Pack: false));
      string dllPath = Path.Combine("VFS", "ProgramFilesX86", "Microsoft Visual Studio", "VB98", "VB6IDEMouseWheelAddin.dll");
      Assert.False(File.Exists(Path.Combine(off.LayoutDirectory, dllPath)));
      string offIni = Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine(off.LayoutDirectory, "VFS", "Windows", "VBAddin.INI")));
      Assert.Contains("[Add-Ins32]", offIni, StringComparison.Ordinal);
      Assert.DoesNotContain(iniLine, offIni, StringComparison.Ordinal);
      Assert.DoesNotContain(off.Missing, entry => entry.RelativePath == PackageOptions.MouseWheel.AddedFiles[0]);
      string offRegistry = Path.Combine(off.LayoutDirectory, "Registry.dat");
      Assert.False(OptionalRegistry.ContainsKey(offRegistry, @"REGISTRY\MACHINE\SOFTWARE\Classes\VB6IDEMouseWheelAddin.Connect"));
      Assert.False(OptionalRegistry.ContainsKey(offRegistry, @"REGISTRY\MACHINE\SOFTWARE\Classes\TypeLib\{1B45A1FF-B7A8-4D8D-9221-427693E491B2}"));
      Assert.False(OptionalRegistry.ContainsKey(offRegistry, @"REGISTRY\MACHINE\SOFTWARE\Classes\Interface\{3AB8D407-9177-4E4D-B49F-F59B69E2FF54}"));
      Assert.False(OptionalRegistry.ContainsKey(offRegistry, @"REGISTRY\MACHINE\SOFTWARE\Classes\WOW6432Node\CLSID\{C3A92F28-6ABC-444C-BFCB-07DE046E7B5E}"));
      Assert.False(OptionalRegistry.ContainsKey(offRegistry, @"REGISTRY\MACHINE\SOFTWARE\Classes\WOW6432Node\Interface\{3AB8D407-9177-4E4D-B49F-F59B69E2FF54}"));
      Assert.True(OptionalRegistry.ContainsKey(offRegistry, @"REGISTRY\MACHINE\SOFTWARE\Classes\.bas"));

      PackageBuildResult on = builder.Build(new PackageBuildRequest([source], outputOn, "CN=Layout Test", Pack: false, EnabledOptions: [PackageOptions.MouseWheelId]));
      Assert.Equal(dll, File.ReadAllBytes(Path.Combine(on.LayoutDirectory, dllPath)));
      string onIni = Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine(on.LayoutDirectory, "VFS", "Windows", "VBAddin.INI")));
      Assert.Contains(iniLine, onIni, StringComparison.Ordinal);
      Assert.DoesNotContain(on.Missing, entry => entry.RelativePath == PackageOptions.MouseWheel.AddedFiles[0]);
      string onRegistry = Path.Combine(on.LayoutDirectory, "Registry.dat");
      Assert.True(OptionalRegistry.ContainsKey(onRegistry, @"REGISTRY\MACHINE\SOFTWARE\Classes\VB6IDEMouseWheelAddin.Connect"));
      Assert.True(OptionalRegistry.ContainsKey(onRegistry, @"REGISTRY\MACHINE\SOFTWARE\Classes\TypeLib\{1B45A1FF-B7A8-4D8D-9221-427693E491B2}"));
      Assert.True(OptionalRegistry.ContainsKey(onRegistry, @"REGISTRY\MACHINE\SOFTWARE\Classes\Interface\{3AB8D407-9177-4E4D-B49F-F59B69E2FF54}"));
      Assert.True(OptionalRegistry.ContainsKey(onRegistry, @"REGISTRY\MACHINE\SOFTWARE\Classes\.bas"));
    }
    finally
    {
      foreach (string directory in new[] { source, outputOff, outputOn })
      {
        if (Directory.Exists(directory))
        {
          Directory.Delete(directory, recursive: true);
        }
      }
    }
  }

  [Fact]
  public void Option_can_replace_several_files_and_keep_their_registry_keys()
  {
    string source = Path.Combine(Path.GetTempPath(), "sixpack-pack-src-" + Guid.NewGuid().ToString("n"));
    string outputOff = Path.Combine(Path.GetTempPath(), "sixpack-pack-off-" + Guid.NewGuid().ToString("n"));
    string outputOn = Path.Combine(Path.GetTempPath(), "sixpack-pack-on-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(source);
    try
    {
      byte[] sp6 = Encoding.ASCII.GetBytes("sp6");
      byte[] pack = Encoding.ASCII.GetBytes("pack-c2");
      byte[] oldHeader = Encoding.ASCII.GetBytes("old");
      byte[] sse = Encoding.ASCII.GetBytes("sse");
      byte[] mmx = Encoding.ASCII.GetBytes("mmx");
      string sp6Hash = HashBytes(sp6);
      string packHash = HashBytes(pack);
      string oldHash = HashBytes(oldHeader);
      string sseHash = HashBytes(sse);
      string mmxHash = HashBytes(mmx);
      string compiler = "VC98/Bin/C2.DLL";
      string header = "VC98/Include/xmmintrin.h";
      string added = "VC98/Include/mmintrin.h";
      const string Classes = @"REGISTRY\MACHINE\SOFTWARE\Classes";
      PackageOption processorPack = new(
        "processor-pack",
        "Processor Pack",
        "Replaces the compiler back end and adds intrinsic headers.",
        "Include the Processor Pack",
        [added],
        [
          new OptionReplacement(compiler, packHash, pack.Length),
          new OptionReplacement(header, sseHash, sse.Length),
        ],
        [new OptionRegistryKey("Registry.dat", Classes, @"VB6IDEMouseWheelAddin.Connect")],
        [],
        []);
      MemoryInventory inventory = new(
      [
        new InventoryEntry(compiler, sp6Hash, sp6.Length, true),
        new InventoryEntry(header, oldHash, oldHeader.Length, true),
        new InventoryEntry(added, mmxHash, mmx.Length, false),
      ]);
      PackageOptionSelection offSelection = PackageOptionSelection.For([processorPack], []);
      PackageOptionSelection onSelection = PackageOptionSelection.For([processorPack], [processorPack.Id]);
      MatchService match = new(new UnusedOpener(), new Sha256FileHasher(), inventory);
      MatchResult offMatch = match.Match([], null, default, offSelection);
      Assert.Equal(2, offMatch.RequiredCount);
      Assert.Contains(offMatch.Missing, entry => entry.RelativePath == compiler && entry.Sha256 == sp6Hash);
      Assert.Contains(offMatch.Missing, entry => entry.RelativePath == header && entry.Sha256 == oldHash);
      Assert.DoesNotContain(offMatch.Missing, entry => entry.RelativePath == added);
      MatchResult onMatch = match.Match([], null, default, onSelection);
      Assert.Equal(3, onMatch.RequiredCount);
      Assert.Contains(onMatch.Missing, entry => entry.RelativePath == compiler && entry.Sha256 == packHash);
      Assert.Contains(onMatch.Missing, entry => entry.RelativePath == header && entry.Sha256 == sseHash);
      Assert.Contains(onMatch.Missing, entry => entry.RelativePath == added && entry.Required);

      File.WriteAllBytes(Path.Combine(source, "sp6.bin"), sp6);
      File.WriteAllBytes(Path.Combine(source, "pack.bin"), pack);
      File.WriteAllBytes(Path.Combine(source, "old.bin"), oldHeader);
      File.WriteAllBytes(Path.Combine(source, "sse.bin"), sse);
      File.WriteAllBytes(Path.Combine(source, "mmx.bin"), mmx);
      PackageBuilder builder = new(new SevenZipSourceOpener(), new Sha256FileHasher(), inventory);
      PackageBuildResult off = builder.Build(new PackageBuildRequest([source], outputOff, "CN=Layout Test", Pack: false), offSelection, null);
      Assert.Equal(sp6, File.ReadAllBytes(LayoutFile(off.LayoutDirectory, compiler)));
      Assert.Equal(oldHeader, File.ReadAllBytes(LayoutFile(off.LayoutDirectory, header)));
      Assert.False(File.Exists(LayoutFile(off.LayoutDirectory, added)));
      string offRegistry = Path.Combine(off.LayoutDirectory, "Registry.dat");
      Assert.False(OptionalRegistry.ContainsKey(offRegistry, Classes + @"\VB6IDEMouseWheelAddin.Connect"));
      Assert.True(OptionalRegistry.ContainsKey(offRegistry, Classes + @"\TypeLib\{1B45A1FF-B7A8-4D8D-9221-427693E491B2}"));
      Assert.True(OptionalRegistry.ContainsKey(offRegistry, Classes + @"\.bas"));

      PackageBuildResult on = builder.Build(new PackageBuildRequest([source], outputOn, "CN=Layout Test", Pack: false), onSelection, null);
      Assert.Equal(pack, File.ReadAllBytes(LayoutFile(on.LayoutDirectory, compiler)));
      Assert.Equal(sse, File.ReadAllBytes(LayoutFile(on.LayoutDirectory, header)));
      Assert.Equal(mmx, File.ReadAllBytes(LayoutFile(on.LayoutDirectory, added)));
      string onRegistry = Path.Combine(on.LayoutDirectory, "Registry.dat");
      Assert.True(OptionalRegistry.ContainsKey(onRegistry, Classes + @"\VB6IDEMouseWheelAddin.Connect"));
      Assert.True(OptionalRegistry.ContainsKey(onRegistry, Classes + @"\.bas"));
    }
    finally
    {
      foreach (string directory in new[] { source, outputOff, outputOn })
      {
        if (Directory.Exists(directory))
        {
          Directory.Delete(directory, recursive: true);
        }
      }
    }
  }

  [Fact]
  public void Processor_pack_stays_off_until_selected()
  {
    CatalogInventory inventory = new();
    InventoryEntry compiler = inventory.Entries.Single(entry => entry.RelativePath == "ProgramFilesX86/Microsoft Visual Studio/VC98/Bin/C2.DLL");
    Assert.Equal("3f2b5f43e3172d38651886bd2599957298d9fa42d06684a752e381c17572b12f", compiler.Sha256);
    Assert.Equal(737329, compiler.Size);
    Assert.True(compiler.Required);
    InventoryEntry floating = inventory.Entries.Single(entry => entry.RelativePath == "ProgramFilesX86/Microsoft Visual Studio/VC98/Include/FPIEEE.H");
    Assert.Equal("6cea45ca567416a5a74065194220e198644ad1f095cbcc6ba095ffd63f7e1a0d", floating.Sha256);
    Assert.Equal(6603, floating.Size);
    PackageOptionSelection off = PackageOptionSelection.For([]);
    PackageOptionSelection on = PackageOptionSelection.For([PackageOptions.ProcessorPackId]);
    Assert.Equal(compiler.Sha256, off.Apply(compiler).Sha256);
    InventoryEntry packed = on.Apply(compiler);
    Assert.Equal("6c8e3988a5ccd69a9f9829b5c7512848d71c018b8d24be3928d7b00b5f79f231", packed.Sha256);
    Assert.Equal(856113, packed.Size);
    string intrinsic = "ProgramFilesX86/Microsoft Visual Studio/VC98/Include/MMINTRIN.H";
    Assert.True(off.Omits(intrinsic));
    Assert.False(on.Omits(intrinsic));
    InventoryEntry added = inventory.Entries.Single(entry => entry.RelativePath == intrinsic);
    Assert.False(added.Required);
    Assert.Equal("bbfdf88c4212d2ff82510a619b8aeba0c8132da9019b08f1578754ea328d860f", added.Sha256);
    Assert.Equal(5680, added.Size);
    Assert.True(on.Apply(added).Required);
    InventoryEntry assembler = inventory.Entries.Single(entry => entry.RelativePath == "ProgramFilesX86/Microsoft Visual Studio/VC98/Bin/H2INC.EXE");
    Assert.Equal("5ee5330c081cdad5d05ccc81b28434de0f51c4527009934a20379f18e0c115b4", assembler.Sha256);
    Assert.Equal(249344, assembler.Size);
    Assert.Equal(65, PackageOptions.ProcessorPack.AddedFiles.Count);
    Assert.Equal(2, PackageOptions.ProcessorPack.Replacements.Count);
    foreach (string path in PackageOptions.ProcessorPack.AddedFiles)
    {
      Assert.False(inventory.Entries.Single(entry => entry.RelativePath == path).Required);
      Assert.True(off.Omits(path));
      Assert.False(on.Omits(path));
    }

    Assert.DoesNotContain(PackageOptions.ProcessorPack.AddedFiles, path => path.EndsWith("FPIEEE.H", StringComparison.OrdinalIgnoreCase));
    Assert.DoesNotContain(PackageOptions.ProcessorPack.Replacements, replacement => replacement.RelativePath.EndsWith("FPIEEE.H", StringComparison.OrdinalIgnoreCase));
    string hive = Path.Combine(Path.GetTempPath(), "sixpack-pp-" + Guid.NewGuid().ToString("n") + ".dat");
    try
    {
      using (Stream input = PackageHiveTemplates.OpenRegistry())
      using (FileStream output = File.Create(hive))
      {
        input.CopyTo(output);
      }

      string key = PackageOptions.ProcessorPack.RegistryValues[0].Key;
      Assert.False(OptionalRegistry.TryRead(hive, key, "ProcessorPack", out _, out _));
      OptionalRegistry.Set(hive, PackageOptions.ProcessorPack.RegistryValues);
      Assert.True(OptionalRegistry.TryRead(hive, key, "ProcessorPack", out uint type, out byte[] data));
      Assert.Equal(1u, type);
      Assert.Empty(data);
      Assert.True(OptionalRegistry.TryRead(hive, key, "latest", out uint latestType, out byte[] latest));
      Assert.Equal(4u, latestType);
      Assert.Equal(6, BitConverter.ToInt32(latest));
      Assert.True(OptionalRegistry.TryRead(hive, key, "sp6", out _, out _));
      Assert.True(OptionalRegistry.TryRead(hive, key, "sp5", out _, out _));
    }
    finally
    {
      if (File.Exists(hive))
      {
        File.Delete(hive);
      }
    }
  }

  [Fact]
  public void Settings_keep_an_older_mouse_wheel_choice()
  {
    string path = Path.Combine(Path.GetTempPath(), "sixpack-settings-" + Guid.NewGuid().ToString("n") + ".json");
    try
    {
      File.WriteAllText(path, """{ "MouseWheelAddin": true }""");
      JsonSettingsStore stored = new(path);
      Assert.Contains(PackageOptions.MouseWheelId, stored.EnabledOptions);
      stored.SaveEnabledOptions([]);
      JsonSettingsStore cleared = new(path);
      Assert.Empty(cleared.EnabledOptions);

      File.WriteAllText(path, """{ "MouseWheelAddin": true, "EnabledOptions": [] }""");
      JsonSettingsStore listed = new(path);
      Assert.Empty(listed.EnabledOptions);
    }
    finally
    {
      if (File.Exists(path))
      {
        File.Delete(path);
      }
    }
  }

  [Fact]
  public void Match_writes_setup_ini_files_without_a_source()
  {
    Sha256FileHasher hasher = new();
    List<InventoryEntry> entries = [];
    foreach (CreatedFiles.CreatedFile file in CreatedFiles.Files)
    {
      entries.Add(new InventoryEntry("Windows/" + file.Name, file.Sha256, file.Size, true));
    }

    entries.Add(new InventoryEntry("Common AppData/Microsoft/Machine Debug Manager/mdm.ini", CreatedFiles.Files[0].Sha256, CreatedFiles.Files[0].Size, false));
    entries.Add(new InventoryEntry("Common/VSS/data/names.dat", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", 4, true));
    MatchService match = new(new UnusedOpener(), hasher, new MemoryInventory(entries));
    MatchResult result = match.Match([]);
    Assert.Equal(CreatedFiles.Files.Count, result.FoundRequiredCount);
    Assert.Contains(result.Found, entry => entry.RelativePath == "Common AppData/Microsoft/Machine Debug Manager/mdm.ini");
    Assert.Contains(result.Missing, entry => entry.RelativePath == "Common/VSS/data/names.dat");
    Assert.Contains($"writes {CreatedFiles.Files.Count} files", result.Message, StringComparison.Ordinal);
  }

  [Fact]
  public void Installed_ini_text_adds_the_setup_lines()
  {
    string rose = "TimeStampLog=Yes\r\n\r\n[Visual Modeler Script Events]\r\n";
    string rosePath = "ProgramFilesX86/Microsoft Visual Studio/Common/Tools/VS-Ent98/vmodeler/ROSE.INI";
    string added = InstalledIniText.Apply(rosePath, rose);
    Assert.Contains("TimeStampLog=Yes\r\nVisibilityAsIcons=Yes\r\n", added, StringComparison.Ordinal);
    Assert.Equal(added, InstalledIniText.Apply(rosePath, added));

    string srcsafe = "File_Types = VB(*.bas)";
    string srcsafePath = "ProgramFilesX86/Microsoft Visual Studio/Common/VSS/srcsafe.ini";
    string images = InstalledIniText.Apply(srcsafePath, srcsafe);
    Assert.EndsWith("\r\nImg_File = HTMLFILE.GIF\r\nImg_Folder = FOLDER.GIF\r\n", images, StringComparison.Ordinal);
    Assert.Equal(images, InstalledIniText.Apply(srcsafePath, images));
    Assert.Equal(srcsafe, InstalledIniText.Apply("ProgramFilesX86/Microsoft Visual Studio/Common/VSS/template/SRCSAFE.INI", srcsafe));
  }

  [Fact]
  public void Match_counts_a_system_file_windows_already_has()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-windows-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(root);
    try
    {
      string runtime = Path.Combine(root, "MSVBVM60.DLL");
      File.WriteAllText(runtime, "windows-runtime");
      string other = Path.Combine(root, "TLBINF32.DLL");
      File.WriteAllText(other, "different");
      string common = Path.Combine(root, "comctl32.dll");
      File.WriteAllText(common, "win10-comctl");
      Sha256FileHasher hasher = new();
      string runtimeHash = hasher.Hash(new MemoryStream("windows-runtime"u8.ToArray()));
      string catalogHash = hasher.Hash(new MemoryStream("catalog-runtime"u8.ToArray()));
      string commonHash = hasher.Hash(new MemoryStream("win10-comctl"u8.ToArray()));
      MemoryInventory inventory = new(
      [
        new InventoryEntry("SystemX86/MSVBVM60.DLL", runtimeHash, new FileInfo(runtime).Length, true),
        new InventoryEntry("SystemX86/TLBINF32.DLL", catalogHash, new FileInfo(other).Length, true),
        new InventoryEntry("ProgramFilesX86/Microsoft Visual Studio/Common/Tools/VB/Controls/Controls_Backup/comctl32.dll", commonHash, new FileInfo(common).Length, true),
        new InventoryEntry("Common/VSS/data/names.dat", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", 4, true),
      ]);
      MatchService match = new(new UnusedOpener(), hasher, inventory, new FixedWindowsFiles(root));
      MatchResult result = match.Match([]);
      Assert.Equal(2, result.FoundRequiredCount);
      Assert.DoesNotContain(result.Missing, entry => entry.RelativePath == "SystemX86/MSVBVM60.DLL");
      Assert.DoesNotContain(result.Missing, entry => entry.RelativePath.EndsWith("comctl32.dll", StringComparison.OrdinalIgnoreCase));
      Assert.Contains(result.Missing, entry => entry.RelativePath == "SystemX86/TLBINF32.DLL");
      Assert.Contains(result.Missing, entry => entry.RelativePath == "Common/VSS/data/names.dat");
      Assert.Contains("Windows already has 2 matching files", result.Message, StringComparison.Ordinal);
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void Match_counts_a_different_control_backup_from_syswow64()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-backup-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(root);
    try
    {
      File.WriteAllText(Path.Combine(root, "comctl32.dll"), "this-windows-comctl");
      File.WriteAllText(Path.Combine(root, "comdlg32.dll"), "this-windows-comdlg-longer");
      Sha256FileHasher hasher = new();
      MemoryInventory inventory = new(
      [
        new InventoryEntry("ProgramFilesX86/Microsoft Visual Studio/Common/Tools/VB/Controls/Controls_Backup/comctl32.dll", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", 568144, true),
        new InventoryEntry("ProgramFilesX86/Microsoft Visual Studio/Common/Tools/VB/Controls/Controls_Backup/comdlg32.dll", "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", 688128, true),
        new InventoryEntry("SystemX86/MSVBVM60.DLL", "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc", 1436032, true),
        new InventoryEntry("Common/VSS/data/names.dat", "dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd", 4, true),
      ]);
      MatchService match = new(new UnusedOpener(), hasher, inventory, new FixedWindowsFiles(root));
      MatchResult result = match.Match([]);
      Assert.Equal(2, result.FoundRequiredCount);
      Assert.DoesNotContain(result.Missing, entry => entry.RelativePath.EndsWith("comctl32.dll", StringComparison.OrdinalIgnoreCase));
      Assert.DoesNotContain(result.Missing, entry => entry.RelativePath.EndsWith("comdlg32.dll", StringComparison.OrdinalIgnoreCase));
      Assert.Contains(result.Missing, entry => entry.RelativePath == "SystemX86/MSVBVM60.DLL");
      Assert.Contains(result.Missing, entry => entry.RelativePath == "Common/VSS/data/names.dat");
      Assert.Contains("Windows supplies 2 control backups from SysWOW64", result.Message, StringComparison.Ordinal);
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void Match_one_file_fills_every_row_with_its_hash()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-shared-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(root);
    try
    {
      File.WriteAllText(Path.Combine(root, "MSPDB60.DLL"), "same-bytes");
      File.WriteAllText(Path.Combine(root, "MSPDB60-copy.DLL"), "same-bytes");
      File.WriteAllText(Path.Combine(root, "extra.txt"), "nope");
      Sha256FileHasher hasher = new();
      string hash = hasher.Hash(new MemoryStream("same-bytes"u8.ToArray()));
      MemoryInventory inventory = new(
      [
        new InventoryEntry("Common/MSDev98/Bin/MSPDB60.DLL", hash, 10, true),
        new InventoryEntry("VB98/MSPDB60.DLL", hash, 10, true),
        new InventoryEntry("VC98/Bin/MSPDB60.DLL", hash, 10, true),
      ]);
      MatchService match = new(new SevenZipSourceOpener(), hasher, inventory);
      MatchResult result = match.Match([root]);
      Assert.Equal(3, result.FoundRequiredCount);
      Assert.Empty(result.Missing);
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void Match_reads_two_folders_together()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-parallel-" + Guid.NewGuid().ToString("n"));
    string first = Path.Combine(root, "one");
    string second = Path.Combine(root, "two");
    Directory.CreateDirectory(first);
    Directory.CreateDirectory(second);
    try
    {
      File.WriteAllText(Path.Combine(first, "a.txt"), "abc");
      File.WriteAllText(Path.Combine(second, "b.txt"), "zzz");
      Sha256FileHasher hasher = new();
      string hashA;
      string hashB;
      using (MemoryStream stream = new(System.Text.Encoding.ASCII.GetBytes("abc")))
      {
        hashA = hasher.Hash(stream);
      }

      using (MemoryStream stream = new(System.Text.Encoding.ASCII.GetBytes("zzz")))
      {
        hashB = hasher.Hash(stream);
      }

      MemoryInventory inventory = new(
      [
        new InventoryEntry("a.txt", hashA, 3, true),
        new InventoryEntry("b.txt", hashB, 3, true),
      ]);
      MatchService match = new(new SevenZipSourceOpener(), hasher, inventory);
      MatchResult result = match.Match([first, second]);
      Assert.Equal(2, result.FoundRequiredCount);
      Assert.Empty(result.Missing);
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void Match_reuses_a_parsed_source_until_one_is_removed()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-remember-" + Guid.NewGuid().ToString("n"));
    string first = Path.Combine(root, "one");
    string second = Path.Combine(root, "two");
    Directory.CreateDirectory(first);
    Directory.CreateDirectory(second);
    try
    {
      File.WriteAllText(Path.Combine(first, "a.txt"), "abc");
      File.WriteAllText(Path.Combine(second, "b.txt"), "zzz");
      Sha256FileHasher hasher = new();
      string hashA = hasher.Hash(new MemoryStream("abc"u8.ToArray()));
      string hashB = hasher.Hash(new MemoryStream("zzz"u8.ToArray()));
      MemoryInventory inventory = new(
      [
        new InventoryEntry("a.txt", hashA, 3, true),
        new InventoryEntry("b.txt", hashB, 3, true),
      ]);
      CountingOpener opener = new(new SevenZipSourceOpener());
      MatchService match = new(opener, hasher, inventory);
      int cleared = 0;
      match.RememberedCleared += (_, _) => cleared++;

      MatchResult firstPass = match.Match([first]);
      Assert.Equal(1, firstPass.FoundRequiredCount);
      Assert.Equal(1, opener.Reads);

      MatchResult repeated = match.Match([first]);
      Assert.Equal(1, repeated.FoundRequiredCount);
      Assert.Equal(1, opener.Reads);

      MatchResult added = match.Match([first, second]);
      Assert.Equal(2, added.FoundRequiredCount);
      Assert.Equal(2, opener.Reads);
      Assert.Equal(0, cleared);

      match.ClearRemembered();
      Assert.Equal(1, cleared);
      MatchResult afterRemoval = match.Match([first]);
      Assert.Equal(1, afterRemoval.FoundRequiredCount);
      Assert.Contains(afterRemoval.Missing, entry => entry.RelativePath == "b.txt");
      Assert.Equal(3, opener.Reads);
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
      Assert.True(service.IsValidSubject("SixPack"));
      Assert.True(service.IsValidSubject("Your Name"));
      Assert.True(CertificateService.TryEnsureCommonName("SixPack", out string plain));
      Assert.Equal("CN=SixPack", plain);
      Assert.True(CertificateService.TryEnsureCommonName("  Your Name  ", out string spaced));
      Assert.Equal("CN=Your Name", spaced);
      Assert.True(CertificateService.TryEnsureCommonName("CN=SixPack Test", out string supplied));
      Assert.Equal("CN=SixPack Test", supplied);
      Assert.True(CertificateService.TryEnsureCommonName("Smith, Jane", out string quoted));
      Assert.Equal("CN=\"Smith, Jane\"", quoted);
      Assert.False(service.IsValidSubject("  "));
      Assert.False(service.IsValidSubject("CN="));
      Assert.False(service.IsValidSubject("O=Contoso"));

      string plainPath = Path.Combine(root, "plain.pfx");
      CertificateInfo fromName = service.Create(new NewCertificateRequest("SixPack", "test", plainPath, "secret", false));
      Assert.Contains("CN=SixPack", fromName.Subject, StringComparison.OrdinalIgnoreCase);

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
  public void Sdk_packaging_tools_ship_with_the_microsoft_copyright()
  {
    string directory = SdkPackagingTools.Directory();
    Assert.All(SdkPackagingTools.FileNames, name =>
    {
      string path = Path.Combine(directory, name.Replace('/', Path.DirectorySeparatorChar));
      Assert.True(File.Exists(path), path);
    });

    string notice = File.ReadAllText(Path.Combine(directory, "NOTICE.txt"));
    Assert.Contains("© Microsoft Corporation. All rights reserved.", notice, StringComparison.Ordinal);
    Assert.Contains("https://aka.ms/WinSDKLicenseURL", notice, StringComparison.Ordinal);
    Assert.Contains("https://aka.ms/thirdpartynotices", notice, StringComparison.Ordinal);
    string? license = null;
    for (DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
    {
      string candidate = Path.Combine(dir.FullName, "LICENSE");
      if (File.Exists(candidate))
      {
        license = File.ReadAllText(candidate);
        break;
      }
    }
    Assert.NotNull(license);
    Assert.Contains("Copyright (c) 2026 jeromydean", license, StringComparison.Ordinal);

    FileVersionInfo makeAppx = FileVersionInfo.GetVersionInfo(SdkPackagingTools.MakeAppx());
    Assert.Equal("Microsoft Corporation", makeAppx.CompanyName);
    FileVersionInfo signTool = FileVersionInfo.GetVersionInfo(SdkPackagingTools.SignTool());
    Assert.Equal("Microsoft Corporation", signTool.CompanyName);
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

      int seen = 0;
      opener.ReadEach(zipPath, (file, stream) =>
      {
        seen++;
        using (StreamReader reader = new(stream))
        {
          Assert.Equal("sample.zip/HELLO.TXT", file.RelativePath);
          Assert.Equal("abc", reader.ReadToEnd());
        }
      });
      Assert.Equal(1, seen);
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void SevenZip_reads_an_msix_as_a_zip()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-msix-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(root);
    string packagePath = Path.Combine(root, "sample.msix");
    try
    {
      using (FileStream stream = File.Create(packagePath))
      using (System.IO.Compression.ZipArchive zip = new(stream, System.IO.Compression.ZipArchiveMode.Create))
      {
        System.IO.Compression.ZipArchiveEntry entry = zip.CreateEntry("VFS/ProgramFilesX86/HELLO.TXT");
        using (Stream writer = entry.Open())
        {
          writer.Write("abc"u8);
        }
      }

      SevenZipSourceOpener opener = new();
      SourceDescription description = opener.Describe(packagePath);
      Assert.Equal(SourceKind.Archive, description.Kind);
      Assert.Equal("MSIX", description.Format);
      int seen = 0;
      opener.ReadEach(packagePath, (file, stream) =>
      {
        seen++;
        using (StreamReader reader = new(stream))
        {
          Assert.Equal("sample.msix/VFS/ProgramFilesX86/HELLO.TXT", file.RelativePath);
          Assert.Equal("abc", reader.ReadToEnd());
        }
      });
      Assert.Equal(1, seen);
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void ReadEach_expands_an_msix_inside_a_bundle()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-bundle-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(root);
    string bundlePath = Path.Combine(root, "sample.msixbundle");
    try
    {
      using (MemoryStream package = new())
      {
        using (System.IO.Compression.ZipArchive inner = new(package, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
          System.IO.Compression.ZipArchiveEntry text = inner.CreateEntry("hello.txt");
          using (Stream writer = text.Open())
          {
            writer.Write("abc"u8);
          }
        }

        package.Position = 0;
        using (FileStream stream = File.Create(bundlePath))
        using (System.IO.Compression.ZipArchive outer = new(stream, System.IO.Compression.ZipArchiveMode.Create))
        {
          System.IO.Compression.ZipArchiveEntry nested = outer.CreateEntry("app.msix");
          using (Stream writer = nested.Open())
          {
            package.CopyTo(writer);
          }
        }
      }

      SevenZipSourceOpener opener = new(inlineLimitBytes: 0);
      Dictionary<string, string> seen = new(StringComparer.OrdinalIgnoreCase);
      opener.ReadEach(bundlePath, (file, stream) =>
      {
        using (StreamReader reader = new(stream))
        {
          seen.Add(file.RelativePath, reader.ReadToEnd());
        }
      });
      Assert.Equal("MSIX bundle", opener.Describe(bundlePath).Format);
      Assert.Contains("sample.msixbundle/app.msix", seen.Keys);
      Assert.Equal("abc", seen["sample.msixbundle/app.msix/hello.txt"]);
      AssertScratchIsClear();
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void ReadEach_expands_a_zip_inside_a_zip_and_deletes_temp_files()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-nested-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(root);
    string zipPath = Path.Combine(root, "outer.zip");
    try
    {
      using (MemoryStream inner = new())
      {
        using (System.IO.Compression.ZipArchive innerZip = new(inner, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
          System.IO.Compression.ZipArchiveEntry text = innerZip.CreateEntry("hello.txt");
          using (Stream writer = text.Open())
          {
            writer.Write("abc"u8);
          }
        }

        inner.Position = 0;
        using (FileStream stream = File.Create(zipPath))
        using (System.IO.Compression.ZipArchive outer = new(stream, System.IO.Compression.ZipArchiveMode.Create))
        {
          System.IO.Compression.ZipArchiveEntry nested = outer.CreateEntry("inner.zip");
          using (Stream writer = nested.Open())
          {
            inner.CopyTo(writer);
          }
        }
      }

      SevenZipSourceOpener opener = new(inlineLimitBytes: 0);
      Dictionary<string, string> seen = new(StringComparer.OrdinalIgnoreCase);
      opener.ReadEach(zipPath, (file, stream) =>
      {
        using (StreamReader reader = new(stream))
        {
          seen.Add(file.RelativePath, reader.ReadToEnd());
        }
      });
      Assert.Contains("outer.zip/inner.zip", seen.Keys);
      Assert.Equal("abc", seen["outer.zip/inner.zip/hello.txt"]);
      Assert.Equal(2, seen.Count);
      AssertScratchIsClear();
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public async Task Match_expands_a_cabinet_inside_a_folder()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-cab-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(root);
    try
    {
      string textPath = Path.Combine(root, "hello.txt");
      string cabPath = Path.Combine(root, "hello.cab");
      File.WriteAllText(textPath, "abc");
      using (Process process = new())
      {
        process.StartInfo = new ProcessStartInfo
        {
          FileName = "makecab.exe",
          Arguments = $"\"{textPath}\" \"{cabPath}\"",
          WorkingDirectory = root,
          UseShellExecute = false,
          CreateNoWindow = true,
          RedirectStandardOutput = true,
          RedirectStandardError = true,
        };
        Assert.True(process.Start());
        Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
        Task<string> errorTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        string output = await outputTask;
        string error = await errorTask;
        Assert.True(process.ExitCode == 0, output + error);
      }

      File.Delete(textPath);
      foreach (string extra in new[] { "setup.inf", "setup.rpt" })
      {
        string extraPath = Path.Combine(root, extra);
        if (File.Exists(extraPath))
        {
          File.Delete(extraPath);
        }
      }

      MemoryInventory inventory = new(
      [
        new InventoryEntry("hello.txt", "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", 3, true),
      ]);
      MatchService match = new(new SevenZipSourceOpener(), new Sha256FileHasher(), inventory);
      MatchResult result = match.Match([root]);
      Assert.Equal(1, result.FoundRequiredCount);
      Assert.Empty(result.Missing);
      AssertScratchIsClear();
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void ReadEach_hashes_a_file_that_only_looks_like_an_archive()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-fake-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(root);
    try
    {
      File.WriteAllText(Path.Combine(root, "notes.cab"), "abc");
      SevenZipSourceOpener opener = new();
      int seen = 0;
      opener.ReadEach(root, (file, stream) =>
      {
        seen++;
        Assert.Equal("notes.cab", file.RelativePath);
        using (StreamReader reader = new(stream))
        {
          Assert.Equal("abc", reader.ReadToEnd());
        }
      });
      Assert.Equal(1, seen);
      AssertScratchIsClear();
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void ReadEach_hashes_an_msi_that_is_not_an_installer()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-msi-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(root);
    try
    {
      File.WriteAllText(Path.Combine(root, "notes.msi"), "abc");
      SevenZipSourceOpener opener = new();
      int seen = 0;
      opener.ReadEach(root, (file, stream) =>
      {
        seen++;
        Assert.Equal("notes.msi", file.RelativePath);
        using (StreamReader reader = new(stream))
        {
          Assert.Equal("abc", reader.ReadToEnd());
        }
      });
      Assert.Equal(1, seen);
      AssertScratchIsClear();
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void ReadEach_opens_visual_studio_service_packs_when_present()
  {
    string? exe = FindServicePack("Vs6sp6.exe");
    string? msi = FindServicePack("VB60SP6-KB3096896-x86-ENU.msi");
    if (exe is null || msi is null)
    {
      return;
    }

    SevenZipSourceOpener opener = new();
    HashSet<string> exeFiles = [];
    opener.ReadEach(exe, (file, stream) =>
    {
      exeFiles.Add(file.RelativePath);
      stream.CopyTo(Stream.Null);
    });
    Assert.Contains(exeFiles, path => path.EndsWith("sp698ent.inf", StringComparison.OrdinalIgnoreCase));
    Assert.Contains(exeFiles, path => path.EndsWith("vcredist.exe/VCRedist.inf", StringComparison.OrdinalIgnoreCase));
    Assert.Contains(exeFiles, path => path.EndsWith("RCDATA/CABINET", StringComparison.OrdinalIgnoreCase));
    Assert.DoesNotContain(exeFiles, path => path.EndsWith(".text", StringComparison.OrdinalIgnoreCase));
    AssertScratchIsClear();

    HashSet<string> msiFiles = [];
    Sha256FileHasher hasher = new();
    string adoCabinet = "";
    opener.ReadEach(msi, (file, stream) =>
    {
      msiFiles.Add(file.RelativePath);
      if (file.RelativePath.EndsWith("MSAdoDc.cab", StringComparison.OrdinalIgnoreCase))
      {
        adoCabinet = hasher.Hash(stream);
      }
      else
      {
        stream.CopyTo(Stream.Null);
      }
    });
    Assert.Equal("d61435663acd8ccb641de8fb8735a7778de5c3102904ec5ac03f0b1432dee14d", adoCabinet);
    Assert.Contains(msiFiles, path => path.Contains("product.cab/", StringComparison.OrdinalIgnoreCase)
      && path.EndsWith("MSWINSCK.ocx", StringComparison.OrdinalIgnoreCase));
    Assert.Contains(msiFiles, path => path.EndsWith("MSAdoDc.cab", StringComparison.OrdinalIgnoreCase));
    Assert.Contains(msiFiles, path => path.EndsWith("MSWINSCK.cab", StringComparison.OrdinalIgnoreCase));
    Assert.DoesNotContain(msiFiles, path => path.Contains("!File", StringComparison.Ordinal));
    AssertScratchIsClear();
  }

  [Fact]
  public void ReadEach_hashes_an_exe_inside_an_archive_when_it_cannot_be_extracted()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-exe-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(root);
    string zipPath = Path.Combine(root, "tools.zip");
    try
    {
      using (FileStream stream = File.Create(zipPath))
      using (System.IO.Compression.ZipArchive zip = new(stream, System.IO.Compression.ZipArchiveMode.Create))
      {
        System.IO.Compression.ZipArchiveEntry entry = zip.CreateEntry("hello.exe");
        using (Stream writer = entry.Open())
        {
          writer.Write("abc"u8);
        }
      }

      SevenZipSourceOpener opener = new();
      int seen = 0;
      opener.ReadEach(zipPath, (file, stream) =>
      {
        seen++;
        Assert.Equal("tools.zip/hello.exe", file.RelativePath);
        using (StreamReader reader = new(stream, leaveOpen: true))
        {
          Assert.Equal("abc", reader.ReadToEnd());
        }
      });
      Assert.Equal(1, seen);
      AssertScratchIsClear();
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void ReadEach_expands_microsoft_single_file_compression()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-szdd-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(root);
    string folder = Path.Combine(root, "folder");
    Directory.CreateDirectory(folder);
    byte[] compressed =
    [
      0x53, 0x5A, 0x44, 0x44, 0x88, 0xF0, 0x27, 0x33, 0x41,
      0x00, 0x03, 0x00, 0x00, 0x00,
      0x07, 0x61, 0x62, 0x63,
    ];
    string compressedPath = Path.Combine(folder, "hi.dl_");
    File.WriteAllBytes(compressedPath, compressed);
    string zipPath = Path.Combine(root, "packed.zip");
    try
    {
      using (FileStream stream = File.Create(zipPath))
      using (System.IO.Compression.ZipArchive zip = new(stream, System.IO.Compression.ZipArchiveMode.Create))
      {
        System.IO.Compression.ZipArchiveEntry expand = zip.CreateEntry("hi.dl_");
        using (Stream writer = expand.Open())
        {
          writer.Write(compressed);
        }

        System.IO.Compression.ZipArchiveEntry plain = zip.CreateEntry("note.ex_");
        using (Stream writer = plain.Open())
        {
          writer.Write("abc"u8);
        }
      }

      SevenZipSourceOpener opener = new();
      SourceDescription description = opener.Describe(compressedPath);
      Assert.Equal(SourceKind.Archive, description.Kind);
      Assert.Equal("Microsoft Expand", description.Format);

      List<string> zipFiles = [];
      opener.ReadEach(zipPath, (file, stream) =>
      {
        zipFiles.Add(file.RelativePath);
        if (file.RelativePath.EndsWith("hi.dll", StringComparison.OrdinalIgnoreCase)
          || file.RelativePath.EndsWith("note.ex_", StringComparison.OrdinalIgnoreCase))
        {
          using (StreamReader reader = new(stream, leaveOpen: true))
          {
            Assert.Equal("abc", reader.ReadToEnd());
          }
        }
        else
        {
          stream.CopyTo(Stream.Null);
        }
      });
      Assert.Contains("packed.zip/hi.dl_", zipFiles);
      Assert.Contains("packed.zip/hi.dl_/hi.dll", zipFiles);
      Assert.Contains("packed.zip/note.ex_", zipFiles);
      Assert.Equal(3, zipFiles.Count);

      List<string> folderFiles = [];
      opener.ReadEach(folder, (file, stream) =>
      {
        folderFiles.Add(file.RelativePath);
        if (file.RelativePath.EndsWith("hi.dll", StringComparison.OrdinalIgnoreCase))
        {
          using (StreamReader reader = new(stream, leaveOpen: true))
          {
            Assert.Equal("abc", reader.ReadToEnd());
          }
        }
        else
        {
          stream.CopyTo(Stream.Null);
        }
      });
      Assert.Contains("hi.dl_", folderFiles);
      Assert.Contains("hi.dl_/hi.dll", folderFiles);
      Assert.Equal(2, folderFiles.Count);
      AssertScratchIsClear();
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void ReadEach_opens_installshield_archives()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-is-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(root);
    string folder = Path.Combine(root, "folder");
    Directory.CreateDirectory(folder);
    byte[] archive = InstallShieldZ();
    byte[] engine = InstallShieldEngine();
    File.WriteAllBytes(Path.Combine(folder, "data.z"), archive);
    File.WriteAllBytes(Path.Combine(folder, "_inst32i.ex_"), engine);
    string zipPath = Path.Combine(root, "disk.zip");
    try
    {
      using (FileStream stream = File.Create(zipPath))
      using (System.IO.Compression.ZipArchive zip = new(stream, System.IO.Compression.ZipArchiveMode.Create))
      {
        WriteZip(zip, "data.z", archive);
        WriteZip(zip, "_inst32i.ex_", engine);
        WriteZip(zip, "plain.z", "hello"u8.ToArray());
      }

      SevenZipSourceOpener opener = new();
      SourceDescription description = opener.Describe(Path.Combine(folder, "data.z"));
      Assert.Equal(SourceKind.Archive, description.Kind);
      Assert.Equal("InstallShield", description.Format);
      Assert.Equal("InstallShield", opener.Describe(Path.Combine(folder, "_inst32i.ex_")).Format);
      IReadOnlyList<SourceFile> listed = opener.List(Path.Combine(folder, "data.z"));
      Assert.Contains(listed, file => file.RelativePath == "hi.txt" && file.Size == 3);
      Assert.Contains(listed, file => file.RelativePath == "note.txt" && file.Size == 13);
      using (Stream read = opener.OpenRead(Path.Combine(folder, "data.z"), "note.txt"))
      using (StreamReader reader = new(read))
      {
        Assert.Equal("AIAIAIAIAIAIA", reader.ReadToEnd());
      }

      Dictionary<string, string> zipFiles = ReadText(opener, zipPath);
      Assert.Equal("abc", zipFiles["disk.zip/data.z/hi.txt"]);
      Assert.Equal("AIAIAIAIAIAIA", zipFiles["disk.zip/data.z/note.txt"]);
      Assert.Equal("AIAIAIAIAIAIA", zipFiles["disk.zip/_inst32i.ex_/note.txt"]);
      Assert.Equal("hello", zipFiles["disk.zip/plain.z"]);
      Assert.Contains("disk.zip/data.z", zipFiles.Keys);
      Assert.Contains("disk.zip/_inst32i.ex_", zipFiles.Keys);
      Assert.Equal(6, zipFiles.Count);

      Dictionary<string, string> folderFiles = ReadText(opener, folder);
      Assert.Equal("abc", folderFiles["data.z/hi.txt"]);
      Assert.Equal("AIAIAIAIAIAIA", folderFiles["data.z/note.txt"]);
      Assert.Equal("AIAIAIAIAIAIA", folderFiles["_inst32i.ex_/note.txt"]);
      Assert.Equal(5, folderFiles.Count);
      AssertScratchIsClear();
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void ReadEach_opens_installshield_files_from_the_discs_when_present()
  {
    string? iso = FindIso("VSE600ENU2.ISO");
    if (iso is null)
    {
      return;
    }

    string sevenZip = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "7-Zip", "7z.exe");
    if (!File.Exists(sevenZip))
    {
      return;
    }

    string root = Path.Combine(Path.GetTempPath(), "sixpack-is-disc-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(root);
    try
    {
      using (Process process = new())
      {
        process.StartInfo = new ProcessStartInfo
        {
          FileName = sevenZip,
          Arguments = "e \"" + iso + "\" \"-o" + root + "\" \"FP98EXT\\DATA.Z\" \"FP98EXT\\_INST32I.EX_\" -y",
          UseShellExecute = false,
          CreateNoWindow = true,
          RedirectStandardOutput = true,
          RedirectStandardError = true,
        };
        Assert.True(process.Start());
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, output + error);
      }

      SevenZipSourceOpener opener = new();
      int archive = 0;
      int expanded = 0;
      opener.ReadEach(root, (file, stream) =>
      {
        stream.CopyTo(Stream.Null);
        if (file.RelativePath.Contains('/'))
        {
          expanded++;
        }
        else
        {
          archive++;
        }
      });
      Assert.Equal(2, archive);
      Assert.True(expanded > 0, "InstallShield archives on the disc did not expand.");
      AssertScratchIsClear();
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  private static string? FindIso(string name)
  {
    DirectoryInfo? directory = new(AppContext.BaseDirectory);
    while (directory is not null)
    {
      string candidate = Path.Combine(directory.FullName, "isos", name);
      if (File.Exists(candidate))
      {
        return candidate;
      }

      directory = directory.Parent;
    }

    return null;
  }

  private static void WriteZip(System.IO.Compression.ZipArchive zip, string name, byte[] bytes)
  {
    System.IO.Compression.ZipArchiveEntry entry = zip.CreateEntry(name);
    using (Stream writer = entry.Open())
    {
      writer.Write(bytes);
    }
  }

  private static Dictionary<string, string> ReadText(SevenZipSourceOpener opener, string source)
  {
    Dictionary<string, string> found = new(StringComparer.OrdinalIgnoreCase);
    opener.ReadEach(source, (file, stream) =>
    {
      using (StreamReader reader = new(stream, leaveOpen: true))
      {
        found[file.RelativePath] = reader.ReadToEnd();
      }
    });
    return found;
  }

  private static byte[] InstallShieldZ()
  {
    byte[] blast = [0x00, 0x04, 0x82, 0x24, 0x25, 0x8F, 0x80, 0x7F];
    byte[] archive = new byte[155];
    archive[0] = 0x13;
    archive[1] = 0x5D;
    archive[2] = 0x65;
    archive[3] = 0x8C;
    archive[4] = 0x3A;
    archive[5] = 0x01;
    archive[6] = 0x02;
    WriteU16(archive, 12, 2);
    WriteU32(archive, 41, 64);
    WriteU16(archive, 49, 1);
    WriteU32(archive, 51, 70);
    WriteU16(archive, 64, 2);
    WriteU16(archive, 66, 6);
    WriteMember(archive, 70, "hi.txt", 144, [0x61, 0x62, 0x63], stored: true);
    WriteMember(archive, 106, "note.txt", 147, blast, stored: false);
    "abc"u8.CopyTo(archive.AsSpan(144));
    blast.CopyTo(archive.AsSpan(147));
    return archive;
  }

  private static void WriteMember(byte[] archive, int at, string name, int dataAt, byte[] data, bool stored)
  {
    byte[] fileName = System.Text.Encoding.ASCII.GetBytes(name);
    WriteU32(archive, at + 3, (uint)data.Length);
    WriteU32(archive, at + 7, stored ? (uint)data.Length : (uint)data.Length);
    WriteU32(archive, at + 11, (uint)dataAt);
    WriteU16(archive, at + 23, (ushort)(30 + fileName.Length));
    archive[at + 25] = stored ? (byte)0x10 : (byte)0;
    archive[at + 29] = (byte)fileName.Length;
    fileName.CopyTo(archive.AsSpan(at + 30));
    if (!stored)
    {
      WriteU32(archive, at + 3, 13);
    }
  }

  private static byte[] InstallShieldEngine()
  {
    byte[] blast = [0x00, 0x04, 0x82, 0x24, 0x25, 0x8F, 0x80, 0x7F];
    byte[] name = "note.txt"u8.ToArray();
    byte[] archive = new byte[122 + blast.Length];
    archive[0] = 0x2A;
    archive[1] = 0xAB;
    archive[2] = 0x79;
    archive[3] = 0xD8;
    archive[5] = 0x01;
    WriteU16(archive, 78, 1);
    WriteU32(archive, 82, 122);
    WriteU32(archive, 86, (uint)blast.Length);
    WriteU32(archive, 90, 13);
    WriteU16(archive, 102, (ushort)name.Length);
    name.CopyTo(archive.AsSpan(104));
    WriteU16(archive, 112, (ushort)name.Length);
    name.CopyTo(archive.AsSpan(114));
    blast.CopyTo(archive.AsSpan(122));
    return archive;
  }

  private static void WriteU16(byte[] data, int offset, ushort value)
  {
    data[offset] = (byte)value;
    data[offset + 1] = (byte)(value >> 8);
  }

  private static void WriteU32(byte[] data, int offset, uint value)
  {
    data[offset] = (byte)value;
    data[offset + 1] = (byte)(value >> 8);
    data[offset + 2] = (byte)(value >> 16);
    data[offset + 3] = (byte)(value >> 24);
  }

  [Fact]
  public void ReadEach_opens_cabinets_named_cab1_and_cab2()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-cabn-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(root);
    string set = Path.Combine(root, "set");
    Directory.CreateDirectory(set);
    try
    {
      File.WriteAllText(Path.Combine(root, "alpha.txt"), "one");
      File.WriteAllText(Path.Combine(root, "beta.txt"), "two");
      MakeCabinet(root, set, "alpha.txt", "alpha.cab1");
      MakeCabinet(root, set, "beta.txt", "beta.cab2");

      string zipPath = Path.Combine(root, "pieces.zip");
      using (FileStream zipStream = File.Create(zipPath))
      using (System.IO.Compression.ZipArchive zip = new(zipStream, System.IO.Compression.ZipArchiveMode.Create))
      {
        foreach (string cabinet in Directory.GetFiles(set))
        {
          System.IO.Compression.ZipArchiveEntry entry = zip.CreateEntry(Path.GetFileName(cabinet));
          using (Stream writer = entry.Open())
          using (FileStream reader = File.OpenRead(cabinet))
          {
            reader.CopyTo(writer);
          }
        }
      }

      SevenZipSourceOpener opener = new();
      Assert.Equal(SourceKind.Archive, opener.Describe(Path.Combine(set, "alpha.cab1")).Kind);
      Assert.Equal("Cabinet", opener.Describe(Path.Combine(set, "beta.cab2")).Format);

      void Check(string source)
      {
        Dictionary<string, string> found = new(StringComparer.OrdinalIgnoreCase);
        opener.ReadEach(source, (file, stream) =>
        {
          using (StreamReader reader = new(stream, leaveOpen: true))
          {
            found[file.RelativePath] = reader.ReadToEnd();
          }
        });
        string alpha = Assert.Single(found.Keys, path => path.EndsWith("alpha.txt", StringComparison.OrdinalIgnoreCase));
        string beta = Assert.Single(found.Keys, path => path.EndsWith("beta.txt", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("one", found[alpha]);
        Assert.Equal("two", found[beta]);
        Assert.Contains(found.Keys, path => path.EndsWith("alpha.cab1", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(found.Keys, path => path.EndsWith("beta.cab2", StringComparison.OrdinalIgnoreCase));
      }

      Check(zipPath);
      Check(set);
      AssertScratchIsClear();
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  private static void MakeCabinet(string root, string set, string fileName, string cabinetName)
  {
    string directive = Path.Combine(root, Path.GetFileNameWithoutExtension(cabinetName) + ".ddf");
    File.WriteAllText(directive, ".Set Cabinet=on\r\n.Set Compress=on\r\n.Set CabinetNameTemplate=" + cabinetName + "\r\n.Set DiskDirectoryTemplate=" + set + "\r\n" + fileName + "\r\n");
    using (Process process = new())
    {
      process.StartInfo = new ProcessStartInfo
      {
        FileName = "makecab.exe",
        Arguments = "/F \"" + directive + "\"",
        WorkingDirectory = root,
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
      };
      Assert.True(process.Start());
      string output = process.StandardOutput.ReadToEnd();
      string error = process.StandardError.ReadToEnd();
      process.WaitForExit();
      Assert.True(process.ExitCode == 0, output + error);
    }
  }

  [Fact]
  public void ReadEach_joins_a_cabinet_that_spans_multiple_files()
  {
    string root = Path.Combine(Path.GetTempPath(), "sixpack-span-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(root);
    try
    {
      byte[] payload = new byte[120000];
      Random.Shared.NextBytes(payload);
      string payloadPath = Path.Combine(root, "payload.bin");
      File.WriteAllBytes(payloadPath, payload);
      string expected = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
      string set = Path.Combine(root, "set");
      Directory.CreateDirectory(set);
      string directive = Path.Combine(root, "span.ddf");
      File.WriteAllText(directive, ".Set Cabinet=on\r\n.Set Compress=on\r\n.Set MaxDiskSize=51200\r\n.Set CabinetNameTemplate=part*.cab\r\n.Set DiskDirectoryTemplate=" + set + "\r\npayload.bin\r\n");
      using (Process process = new())
      {
        process.StartInfo = new ProcessStartInfo
        {
          FileName = "makecab.exe",
          Arguments = "/F \"" + directive + "\"",
          WorkingDirectory = root,
          UseShellExecute = false,
          CreateNoWindow = true,
          RedirectStandardOutput = true,
          RedirectStandardError = true,
        };
        Assert.True(process.Start());
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, output + error);
      }

      string[] cabinets = Directory.GetFiles(set, "part*.cab");
      Assert.True(cabinets.Length > 1, "makecab did not split the cabinet.");
      string zipPath = Path.Combine(root, "parts.zip");
      using (FileStream zipStream = File.Create(zipPath))
      using (System.IO.Compression.ZipArchive zip = new(zipStream, System.IO.Compression.ZipArchiveMode.Create))
      {
        foreach (string cabinet in cabinets)
        {
          System.IO.Compression.ZipArchiveEntry entry = zip.CreateEntry(Path.GetFileName(cabinet));
          using (Stream writer = entry.Open())
          using (FileStream reader = File.OpenRead(cabinet))
          {
            reader.CopyTo(writer);
          }
        }
      }

      SevenZipSourceOpener opener = new();
      Sha256FileHasher hasher = new();
      int payloadFiles = 0;
      opener.ReadEach(zipPath, (file, stream) =>
      {
        if (file.RelativePath.EndsWith("payload.bin", StringComparison.OrdinalIgnoreCase))
        {
          payloadFiles++;
          Assert.Equal(expected, hasher.Hash(stream));
        }
        else
        {
          stream.CopyTo(Stream.Null);
        }
      });
      Assert.Equal(1, payloadFiles);

      payloadFiles = 0;
      opener.ReadEach(set, (file, stream) =>
      {
        if (file.RelativePath.EndsWith("payload.bin", StringComparison.OrdinalIgnoreCase))
        {
          payloadFiles++;
          Assert.Equal(expected, hasher.Hash(stream));
        }
        else
        {
          stream.CopyTo(Stream.Null);
        }
      });
      Assert.Equal(1, payloadFiles);
      AssertScratchIsClear();
    }
    finally
    {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void ReadEach_joins_service_pack_5_cabinets_when_present()
  {
    string? exe = FindServicePack("vs6sp5.exe");
    if (exe is null)
    {
      return;
    }

    SevenZipSourceOpener opener = new();
    Sha256FileHasher hasher = new();
    string wizard = "";
    string dataAccess = "";
    string sourceZip = "";
    opener.ReadEach(exe, (file, stream) =>
    {
      if (file.RelativePath.EndsWith("VFP98/wizards/wzform.app", StringComparison.OrdinalIgnoreCase))
      {
        wizard = hasher.Hash(stream);
      }
      else if (file.RelativePath.EndsWith("common/ide/ide98/redist/mdac_typ.exe", StringComparison.OrdinalIgnoreCase))
      {
        dataAccess = hasher.Hash(stream);
      }
      else if (file.RelativePath.EndsWith("VFP98/tools/xsource/xsource.zip", StringComparison.OrdinalIgnoreCase))
      {
        sourceZip = hasher.Hash(stream);
      }
      else
      {
        stream.CopyTo(Stream.Null);
      }
    });
    Assert.Equal("738335760edfd448138b374677bdcf5961ea0804e6b93a5b89b5b9261726a26d", wizard);
    Assert.Equal("b4893e0fbae52c19e0da0cd699fcf6ce066c91b7c1c12e36095709a32e3af6c0", dataAccess);
    Assert.Equal("431e2ad2db4abf794094a8765f77c36df5632ecc870cd344eb0afc49943232dd", sourceZip);
    AssertScratchIsClear();
  }

  private static string HashBytes(byte[] bytes)
  {
    using MemoryStream stream = new(bytes);
    return new Sha256FileHasher().Hash(stream);
  }

  private static string LayoutFile(string layout, string relativePath)
  {
    return Path.Combine(layout, "VFS", relativePath.Replace('/', Path.DirectorySeparatorChar));
  }

  private static string? FindServicePack(string name)
  {
    DirectoryInfo? directory = new(AppContext.BaseDirectory);
    while (directory is not null)
    {
      string candidate = Path.Combine(directory.FullName, "service packs", name);
      if (File.Exists(candidate))
      {
        return candidate;
      }

      directory = directory.Parent;
    }

    return null;
  }

  private static void AssertScratchIsClear()
  {
    string mine = Path.Combine(Path.GetTempPath(), "SixPack", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
    if (!Directory.Exists(mine))
    {
      return;
    }

    Assert.Empty(Directory.EnumerateFileSystemEntries(mine));
  }

  private sealed class FixedWindowsFiles : InstalledWindowsFiles
  {
    private readonly string _directory;

    public FixedWindowsFiles(string directory)
    {
      _directory = directory;
    }

    public override IEnumerable<string> Candidates(string relativePath)
    {
      yield return Path.Combine(_directory, Path.GetFileName(relativePath));
    }

    public override string? ControlBackup(string relativePath)
    {
      if (!IsControlBackup(relativePath))
      {
        return null;
      }

      return Path.Combine(_directory, Path.GetFileName(relativePath));
    }
  }

  private sealed class CountingOpener : ISourceOpener
  {
    private readonly ISourceOpener _inner;

    public CountingOpener(ISourceOpener inner)
    {
      _inner = inner;
    }

    public int Reads { get; private set; }

    public SourceDescription Describe(string path)
    {
      return _inner.Describe(path);
    }

    public IReadOnlyList<SourceFile> List(string path)
    {
      return _inner.List(path);
    }

    public Stream OpenRead(string path, string relativePath)
    {
      return _inner.OpenRead(path, relativePath);
    }

    public void ReadEach(string path, Action<SourceFile, Stream> consume, Action<SourceFile, SourceReadNotice>? starting = null)
    {
      Reads++;
      _inner.ReadEach(path, consume, starting);
    }

    public void ReadEach<T>(string path, Func<SourceFile, Stream, T> read, Action<SourceFile, T> collect, Action<SourceFile, SourceReadNotice>? starting = null, CancellationToken cancellationToken = default)
    {
      Reads++;
      _inner.ReadEach(path, read, collect, starting, cancellationToken);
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

    public void ReadEach(string path, Action<SourceFile, Stream> consume, Action<SourceFile, SourceReadNotice>? starting = null)
    {
      throw new InvalidOperationException("ReadEach should not run when the catalog is unpublished.");
    }

    public void ReadEach<T>(string path, Func<SourceFile, Stream, T> read, Action<SourceFile, T> collect, Action<SourceFile, SourceReadNotice>? starting = null, CancellationToken cancellationToken = default)
    {
      throw new InvalidOperationException("ReadEach should not run when the catalog is unpublished.");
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
