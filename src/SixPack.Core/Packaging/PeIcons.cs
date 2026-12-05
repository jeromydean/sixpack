namespace SixPack.Core.Packaging;

internal static class PeIcons
{
  internal sealed class Group
  {
    public Group(int id, IReadOnlyList<LogoTiles.RgbaImage> images)
    {
      Id = id;
      Images = images;
    }

    public int Id { get; }

    public IReadOnlyList<LogoTiles.RgbaImage> Images { get; }
  }

  public static IReadOnlyList<Group> Read(string path)
  {
    try
    {
      byte[] file = File.ReadAllBytes(path);
      return Read(file);
    }
    catch (IOException)
    {
      return [];
    }
    catch (UnauthorizedAccessException)
    {
      return [];
    }
  }

  public static IReadOnlyList<Group> Read(byte[] file)
  {
    if (file.Length < 0x100 || file[0] != (byte)'M' || file[1] != (byte)'Z')
    {
      return [];
    }

    int pe = ReadI32(file, 0x3C);
    if (pe <= 0 || pe + 24 > file.Length || ReadU32(file, pe) != 0x00004550)
    {
      return [];
    }

    int sectionCount = ReadU16(file, pe + 6);
    int optionalSize = ReadU16(file, pe + 20);
    int optional = pe + 24;
    if (optional + optionalSize > file.Length || optionalSize < 96)
    {
      return [];
    }

    int magic = ReadU16(file, optional);
    int directory = magic switch
    {
      0x10B => optional + 96,
      0x20B => optional + 112,
      _ => -1,
    };
    int directoryCountOffset = magic == 0x10B ? optional + 92 : optional + 108;
    if (directory < 0 || directoryCountOffset + 4 > file.Length)
    {
      return [];
    }

    int directoryCount = ReadI32(file, directoryCountOffset);
    if (directoryCount < 3 || directory + 3 * 8 > file.Length)
    {
      return [];
    }

    int resourceRva = ReadI32(file, directory + 2 * 8);
    int resourceSize = ReadI32(file, directory + 2 * 8 + 4);
    if (resourceRva <= 0 || resourceSize <= 0)
    {
      return [];
    }

    int sectionTable = optional + optionalSize;
    if (!TryRvaToOffset(file, sectionTable, sectionCount, resourceRva, out int resourceOffset))
    {
      return [];
    }

    List<GroupEntry> groups = new();
    if (!TryCollectGroups(file, sectionTable, sectionCount, resourceOffset, groups))
    {
      return [];
    }

    groups.Sort(static (left, right) =>
    {
      if (left.Named != right.Named)
      {
        return left.Named ? -1 : 1;
      }

      if (left.Named)
      {
        return string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase);
      }

      return left.Id.CompareTo(right.Id);
    });

    List<Group> result = new(groups.Count);
    foreach (GroupEntry entry in groups)
    {
      List<LogoTiles.RgbaImage> images = new();
      foreach (IconImage image in entry.Images)
      {
        LogoTiles.RgbaImage? decoded = DecodeDib(file.AsSpan(image.Offset, image.Length), image.Width, image.Height);
        if (decoded is not null)
        {
          images.Add(decoded);
        }
      }

      if (images.Count > 0)
      {
        result.Add(new Group(entry.Id, images));
      }
    }

    return result;
  }

  internal static LogoTiles.RgbaImage? DecodeDib(ReadOnlySpan<byte> dib, int directoryWidth, int directoryHeight)
  {
    if (dib.Length >= 8 && dib[0] == 137 && dib[1] == 80 && dib[2] == 78 && dib[3] == 71)
    {
      try
      {
        return LogoTiles.Decode(dib.ToArray());
      }
      catch (InvalidDataException)
      {
        return null;
      }
    }

    if (dib.Length < 40)
    {
      return null;
    }

    int header = (int)ReadU32(dib, 0);
    if (header < 40 || header >= dib.Length)
    {
      return null;
    }

    int width = ReadI32(dib, 4);
    int storedHeight = ReadI32(dib, 8);
    int bitCount = ReadU16(dib, 14);
    int compression = ReadI32(dib, 16);
    int colorsUsed = ReadI32(dib, 32);
    if (width <= 0 || width > 256 || storedHeight == 0 || bitCount is not (1 or 4 or 8 or 24 or 32))
    {
      return null;
    }

    if (compression != 0)
    {
      return null;
    }

    int declared = directoryHeight > 0 ? directoryHeight : Math.Abs(storedHeight);
    int stored = Math.Abs(storedHeight);
    int height = stored;
    bool hasMask = false;
    if (declared > 0 && stored == declared * 2)
    {
      height = declared;
      hasMask = true;
    }
    else if (directoryWidth > 0)
    {
      height = declared;
      hasMask = bitCount < 32;
    }

    if (height <= 0 || height > 256 || (directoryWidth > 0 && width != directoryWidth))
    {
      return null;
    }

    int paletteCount = bitCount <= 8 ? (colorsUsed > 0 ? colorsUsed : 1 << bitCount) : 0;
    int palette = header;
    if (palette + paletteCount * 4 > dib.Length)
    {
      return null;
    }

    int xorStride = ((width * bitCount + 31) / 32) * 4;
    int andStride = ((width + 31) / 32) * 4;
    int xorBytes = xorStride * height;
    int andBytes = hasMask ? andStride * height : 0;
    if (palette + paletteCount * 4 + xorBytes + andBytes > dib.Length)
    {
      return null;
    }

    bool bottomUp = storedHeight > 0;
    byte[] pixels = new byte[width * height * 4];
    int xor = palette + paletteCount * 4;
    int maxAlpha = 0;
    for (int y = 0; y < height; y++)
    {
      int sourceY = bottomUp ? height - 1 - y : y;
      ReadOnlySpan<byte> row = dib.Slice(xor + sourceY * xorStride, xorStride);
      for (int x = 0; x < width; x++)
      {
        byte red;
        byte green;
        byte blue;
        byte alpha = 255;
        if (bitCount == 32)
        {
          blue = row[x * 4];
          green = row[x * 4 + 1];
          red = row[x * 4 + 2];
          alpha = row[x * 4 + 3];
          if (alpha > maxAlpha)
          {
            maxAlpha = alpha;
          }
        }
        else if (bitCount == 24)
        {
          blue = row[x * 3];
          green = row[x * 3 + 1];
          red = row[x * 3 + 2];
        }
        else
        {
          int index = bitCount switch
          {
            8 => row[x],
            4 => (row[x / 2] >> ((x % 2) == 0 ? 4 : 0)) & 0xF,
            _ => (row[x / 8] >> (7 - (x % 8))) & 1,
          };
          if (index >= paletteCount)
          {
            return null;
          }

          blue = dib[palette + index * 4];
          green = dib[palette + index * 4 + 1];
          red = dib[palette + index * 4 + 2];
        }

        int at = (y * width + x) * 4;
        pixels[at] = red;
        pixels[at + 1] = green;
        pixels[at + 2] = blue;
        pixels[at + 3] = alpha;
      }
    }

    if (hasMask)
    {
      int mask = xor + xorBytes;
      bool useMask = bitCount < 32 || maxAlpha == 0;
      if (useMask)
      {
        for (int y = 0; y < height; y++)
        {
          int sourceY = bottomUp ? height - 1 - y : y;
          ReadOnlySpan<byte> row = dib.Slice(mask + sourceY * andStride, andStride);
          for (int x = 0; x < width; x++)
          {
            bool transparent = ((row[x / 8] >> (7 - (x % 8))) & 1) == 1;
            if (transparent)
            {
              pixels[(y * width + x) * 4 + 3] = 0;
            }
            else if (bitCount < 32)
            {
              pixels[(y * width + x) * 4 + 3] = 255;
            }
          }
        }
      }
    }
    else if (bitCount == 32 && maxAlpha == 0)
    {
      for (int i = 3; i < pixels.Length; i += 4)
      {
        pixels[i] = 255;
      }
    }

    return new LogoTiles.RgbaImage(width, height, pixels);
  }

  private static bool TryCollectGroups(byte[] file, int sectionTable, int sectionCount, int resourceOffset, List<GroupEntry> groups)
  {
    if (!TryDirectory(file, resourceOffset, 0, out Directory root))
    {
      return false;
    }

    foreach (Entry type in root.Entries)
    {
      if (!type.IsId || type.Id != 14 || !type.Subdirectory)
      {
        continue;
      }

      if (!TryDirectory(file, resourceOffset, type.Offset, out Directory names))
      {
        continue;
      }

      foreach (Entry name in names.Entries)
      {
        if (!name.Subdirectory || !TryDirectory(file, resourceOffset, name.Offset, out Directory languages))
        {
          continue;
        }

        if (languages.Entries.Count == 0 || languages.Entries[0].Subdirectory)
        {
          continue;
        }

        if (!TryData(file, sectionTable, sectionCount, resourceOffset, languages.Entries[0].Offset, out int groupOffset, out int groupLength))
        {
          continue;
        }

        List<IconImage> images = new();
        if (!TryGroupImages(file, sectionTable, sectionCount, resourceOffset, groupOffset, groupLength, images))
        {
          continue;
        }

        groups.Add(new GroupEntry(name.IsId ? name.Id : 0, name.IsId ? "" : name.Name, !name.IsId, images));
      }
    }

    return true;
  }

  private static bool TryGroupImages(byte[] file, int sectionTable, int sectionCount, int resourceOffset, int groupOffset, int groupLength, List<IconImage> images)
  {
    if (groupLength < 6 || groupOffset + groupLength > file.Length)
    {
      return false;
    }

    int count = ReadU16(file, groupOffset + 4);
    if (count <= 0 || count > 64 || 6 + count * 14 > groupLength)
    {
      return false;
    }

    if (!TryDirectory(file, resourceOffset, 0, out Directory root))
    {
      return false;
    }

    Directory icons = default;
    bool foundIcons = false;
    foreach (Entry type in root.Entries)
    {
      if (type.IsId && type.Id == 3 && type.Subdirectory && TryDirectory(file, resourceOffset, type.Offset, out icons))
      {
        foundIcons = true;
        break;
      }
    }

    if (!foundIcons)
    {
      return false;
    }

    for (int index = 0; index < count; index++)
    {
      int entry = groupOffset + 6 + index * 14;
      int width = file[entry] == 0 ? 256 : file[entry];
      int height = file[entry + 1] == 0 ? 256 : file[entry + 1];
      int bytes = ReadI32(file, entry + 8);
      int id = ReadU16(file, entry + 12);
      if (bytes <= 0 || bytes > 1_000_000)
      {
        continue;
      }

      foreach (Entry icon in icons.Entries)
      {
        if (!icon.IsId || icon.Id != id || !icon.Subdirectory)
        {
          continue;
        }

        if (!TryDirectory(file, resourceOffset, icon.Offset, out Directory languages) || languages.Entries.Count == 0)
        {
          break;
        }

        if (TryData(file, sectionTable, sectionCount, resourceOffset, languages.Entries[0].Offset, out int imageOffset, out int imageLength)
          && imageLength >= bytes
          && imageOffset + bytes <= file.Length)
        {
          images.Add(new IconImage(width, height, imageOffset, bytes));
        }

        break;
      }
    }

    return images.Count > 0;
  }

  private static bool TryData(byte[] file, int sectionTable, int sectionCount, int resourceOffset, int relative, out int offset, out int length)
  {
    offset = 0;
    length = 0;
    int at = resourceOffset + relative;
    if (at < 0 || at + 16 > file.Length)
    {
      return false;
    }

    int rva = ReadI32(file, at);
    length = ReadI32(file, at + 4);
    if (length <= 0 || !TryRvaToOffset(file, sectionTable, sectionCount, rva, out offset))
    {
      return false;
    }

    return offset >= 0 && offset + length <= file.Length;
  }

  private static bool TryDirectory(byte[] file, int resourceOffset, int relative, out Directory directory)
  {
    directory = default;
    int at = resourceOffset + relative;
    if (at < 0 || at + 16 > file.Length)
    {
      return false;
    }

    int named = ReadU16(file, at + 12);
    int ids = ReadU16(file, at + 14);
    int count = named + ids;
    if (count < 0 || count > 4096 || at + 16 + count * 8 > file.Length)
    {
      return false;
    }

    List<Entry> entries = new(count);
    for (int index = 0; index < count; index++)
    {
      int entry = at + 16 + index * 8;
      uint name = ReadU32(file, entry);
      uint offset = ReadU32(file, entry + 4);
      bool isName = (name & 0x80000000) != 0;
      string text = "";
      int id = 0;
      if (isName)
      {
        int nameAt = resourceOffset + (int)(name & 0x7FFFFFFF);
        if (nameAt < 0 || nameAt + 2 > file.Length)
        {
          continue;
        }

        int chars = ReadU16(file, nameAt);
        if (chars < 0 || nameAt + 2 + chars * 2 > file.Length)
        {
          continue;
        }

        text = System.Text.Encoding.Unicode.GetString(file, nameAt + 2, chars * 2);
      }
      else
      {
        id = (int)name;
      }

      entries.Add(new Entry(id, text, !isName, (offset & 0x80000000) != 0, (int)(offset & 0x7FFFFFFF)));
    }

    directory = new Directory(entries);
    return true;
  }

  private static bool TryRvaToOffset(byte[] file, int sectionTable, int sectionCount, int rva, out int offset)
  {
    offset = 0;
    if (sectionCount <= 0 || sectionCount > 96)
    {
      return false;
    }

    for (int index = 0; index < sectionCount; index++)
    {
      int section = sectionTable + index * 40;
      if (section + 40 > file.Length)
      {
        return false;
      }

      int virtualSize = ReadI32(file, section + 8);
      int virtualAddress = ReadI32(file, section + 12);
      int rawSize = ReadI32(file, section + 16);
      int rawPointer = ReadI32(file, section + 20);
      int span = Math.Max(virtualSize, rawSize);
      if (rva >= virtualAddress && rva < virtualAddress + span)
      {
        offset = rawPointer + (rva - virtualAddress);
        return offset >= 0 && offset < file.Length;
      }
    }

    return false;
  }

  private static int ReadU16(byte[] file, int offset)
  {
    return file[offset] | (file[offset + 1] << 8);
  }

  private static int ReadU16(ReadOnlySpan<byte> file, int offset)
  {
    return file[offset] | (file[offset + 1] << 8);
  }

  private static int ReadI32(byte[] file, int offset)
  {
    return file[offset] | (file[offset + 1] << 8) | (file[offset + 2] << 16) | (file[offset + 3] << 24);
  }

  private static int ReadI32(ReadOnlySpan<byte> file, int offset)
  {
    return file[offset] | (file[offset + 1] << 8) | (file[offset + 2] << 16) | (file[offset + 3] << 24);
  }

  private static uint ReadU32(byte[] file, int offset)
  {
    return (uint)ReadI32(file, offset);
  }

  private static uint ReadU32(ReadOnlySpan<byte> file, int offset)
  {
    return (uint)ReadI32(file, offset);
  }

  private readonly struct Directory
  {
    public Directory(List<Entry> entries)
    {
      Entries = entries;
    }

    public List<Entry> Entries { get; }
  }

  private readonly record struct Entry(int Id, string Name, bool IsId, bool Subdirectory, int Offset);

  private readonly record struct GroupEntry(int Id, string Name, bool Named, List<IconImage> Images);

  private readonly record struct IconImage(int Width, int Height, int Offset, int Length);
}
