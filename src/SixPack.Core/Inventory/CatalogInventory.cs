using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SixPack.Core.Inventory;

public sealed class CatalogInventory : IInventory
{
  private const string ResourceName = "SixPack.Core.Inventory.inventory.json";

  public CatalogInventory()
  {
    using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
      ?? throw new InvalidOperationException("The catalog resource is missing.");
    CatalogDocument? document = JsonSerializer.Deserialize<CatalogDocument>(stream, SerializerOptions);
    if (document?.Files is null || document.Files.Count == 0)
    {
      throw new InvalidOperationException("The catalog does not list any files.");
    }

    List<InventoryEntry> entries = new(document.Files.Count);
    foreach (CatalogFile file in document.Files)
    {
      if (string.IsNullOrWhiteSpace(file.Path) || file.Sha256.Length != 64)
      {
        throw new InvalidOperationException("The catalog has an entry without a path or SHA-256 hash.");
      }

      entries.Add(new InventoryEntry(file.Path, file.Sha256, file.Size, file.Required));
    }

    Name = document.Name;
    Entries = entries;
  }

  public string Name { get; }

  public bool IsPublished => Entries.Count > 0;

  public IReadOnlyList<InventoryEntry> Entries { get; }

  private static readonly JsonSerializerOptions SerializerOptions = new()
  {
    PropertyNameCaseInsensitive = true,
  };

  private sealed class CatalogDocument
  {
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("files")]
    public List<CatalogFile> Files { get; set; } = [];
  }

  private sealed class CatalogFile
  {
    [JsonPropertyName("path")]
    public string Path { get; set; } = "";

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = "";

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("required")]
    public bool Required { get; set; }
  }
}
