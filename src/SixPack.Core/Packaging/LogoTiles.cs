using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace SixPack.Core.Packaging;

public static class LogoTiles
{
  public const string ResourceName = "SixPack.Core.Assets.logo.png";

  public static Stream Open()
  {
    Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
    if (stream is null)
    {
      throw new InvalidOperationException("The SixPack logo is missing.");
    }

    return stream;
  }

  public static void WriteAssets(string assetDirectory, Stream logo, IEnumerable<string> assetNames)
  {
    Directory.CreateDirectory(assetDirectory);
    using MemoryStream buffer = new();
    logo.CopyTo(buffer);
    byte[] png = buffer.ToArray();
    RgbaImage? image = TryDecode(png);
    Dictionary<string, byte[]> encoded = new(StringComparer.Ordinal);
    foreach (string name in assetNames)
    {
      string fileName = Path.GetFileName(name);
      if (fileName.Length == 0)
      {
        continue;
      }

      byte[] bytes = png;
      if (image is not null)
      {
        (int width, int height) = SizeFor(fileName);
        string key = width.ToString(CultureInfo.InvariantCulture) + "x" + height.ToString(CultureInfo.InvariantCulture);
        if (!encoded.TryGetValue(key, out byte[]? scaled))
        {
          scaled = Encode(image.Scale(width, height));
          encoded.Add(key, scaled);
        }

        bytes = scaled;
      }

      File.WriteAllBytes(Path.Combine(assetDirectory, fileName), bytes);
    }
  }

  internal static byte[] EncodePng(RgbaImage image)
  {
    return Encode(image);
  }

  internal static (int Width, int Height) CanvasSize(string fileName)
  {
    return SizeFor(fileName);
  }

  internal static RgbaImage Decode(byte[] png)
  {
    RgbaImage? image = TryDecode(png);
    if (image is null)
    {
      throw new InvalidDataException("The logo is not an 8-bit RGBA PNG.");
    }

    return image;
  }

  private static RgbaImage? TryDecode(byte[] png)
  {
    try
    {
      return DecodeCore(png);
    }
    catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException)
    {
      return null;
    }
  }

  private static RgbaImage DecodeCore(byte[] png)
  {
    if (png.Length < 8 || png[0] != 137 || png[1] != 80 || png[2] != 78 || png[3] != 71)
    {
      throw new InvalidDataException("The logo is not a PNG.");
    }

    int width = 0;
    int height = 0;
    byte bitDepth = 0;
    byte colorType = 0;
    using MemoryStream idat = new();
    int cursor = 8;
    while (cursor + 12 <= png.Length)
    {
      int length = ChunkLength(png, cursor);
      int dataAt = cursor + 8;
      int next = dataAt + length + 4;
      if (next > png.Length)
      {
        throw new InvalidDataException("The PNG chunk is truncated.");
      }

      byte[] signed = new byte[4 + length];
      Buffer.BlockCopy(png, cursor + 4, signed, 0, signed.Length);
      if (ReadUint(png, dataAt + length) != Crc(signed))
      {
        throw new InvalidDataException("The PNG checksum does not match.");
      }

      string type = Encoding.ASCII.GetString(png, cursor + 4, 4);
      if (type == "IHDR")
      {
        width = ChunkLength(png, dataAt);
        height = ChunkLength(png, dataAt + 4);
        bitDepth = png[dataAt + 8];
        colorType = png[dataAt + 9];
        if (png[dataAt + 10] != 0 || png[dataAt + 11] != 0 || png[dataAt + 12] != 0)
        {
          throw new InvalidDataException("The PNG compression or interlace is unsupported.");
        }
      }
      else if (type == "IDAT")
      {
        idat.Write(png, dataAt, length);
      }
      else if (type == "IEND")
      {
        break;
      }

      cursor = next;
    }

    if (bitDepth != 8 || colorType != 6 || width <= 0 || height <= 0)
    {
      throw new InvalidDataException("The logo is not an 8-bit RGBA PNG.");
    }

    byte[] zlib = idat.ToArray();
    if (zlib.Length < 6)
    {
      throw new InvalidDataException("The PNG image data is missing.");
    }

    int stride = width * 4;
    int expected = height * (stride + 1);
    byte[] inflated = new byte[expected];
    using (MemoryStream deflate = new(zlib, 2, zlib.Length - 6, writable: false))
    using (DeflateStream decoder = new(deflate, CompressionMode.Decompress))
    {
      int filled = 0;
      while (filled < expected)
      {
        int read = decoder.Read(inflated, filled, expected - filled);
        if (read == 0)
        {
          throw new InvalidDataException("The PNG image data ended early.");
        }

        filled += read;
      }
    }

    byte[] pixels = new byte[height * stride];
    byte[] previous = new byte[stride];
    byte[] current = new byte[stride];
    for (int y = 0; y < height; y++)
    {
      int filter = inflated[y * (stride + 1)];
      Unfilter(filter, inflated.AsSpan(y * (stride + 1) + 1, stride), previous, current);
      Buffer.BlockCopy(current, 0, pixels, y * stride, stride);
      Buffer.BlockCopy(current, 0, previous, 0, stride);
    }

    return new RgbaImage(width, height, pixels);
  }

  private static void Unfilter(int filter, ReadOnlySpan<byte> scan, byte[] previous, byte[] destination)
  {
    const int bytesPerPixel = 4;
    for (int i = 0; i < scan.Length; i++)
    {
      byte left = i >= bytesPerPixel ? destination[i - bytesPerPixel] : (byte)0;
      byte up = previous[i];
      byte upLeft = i >= bytesPerPixel ? previous[i - bytesPerPixel] : (byte)0;
      byte value = scan[i];
      destination[i] = filter switch
      {
        0 => value,
        1 => (byte)(value + left),
        2 => (byte)(value + up),
        3 => (byte)(value + ((left + up) / 2)),
        4 => (byte)(value + Paeth(left, up, upLeft)),
        _ => throw new InvalidDataException("The PNG filter is unsupported."),
      };
    }
  }

  private static byte Paeth(byte left, byte up, byte upLeft)
  {
    int estimate = left + up - upLeft;
    int leftDistance = Math.Abs(estimate - left);
    int upDistance = Math.Abs(estimate - up);
    int upLeftDistance = Math.Abs(estimate - upLeft);
    if (leftDistance <= upDistance && leftDistance <= upLeftDistance)
    {
      return left;
    }

    if (upDistance <= upLeftDistance)
    {
      return up;
    }

    return upLeft;
  }

  private static byte[] Encode(RgbaImage image)
  {
    int stride = image.Width * 4;
    byte[] raw = new byte[image.Height * (stride + 1)];
    for (int y = 0; y < image.Height; y++)
    {
      raw[y * (stride + 1)] = 0;
      Buffer.BlockCopy(image.Pixels, y * stride, raw, y * (stride + 1) + 1, stride);
    }

    using MemoryStream png = new();
    png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
    byte[] header = new byte[13];
    WriteInt(header, 0, image.Width);
    WriteInt(header, 4, image.Height);
    header[8] = 8;
    header[9] = 6;
    WriteChunk(png, "IHDR", header);
    WriteChunk(png, "IDAT", Zlib(raw));
    WriteChunk(png, "IEND", []);
    return png.ToArray();
  }

  private static byte[] Zlib(byte[] raw)
  {
    using MemoryStream compressed = new();
    compressed.WriteByte(0x78);
    compressed.WriteByte(0x9C);
    using (DeflateStream deflate = new(compressed, CompressionLevel.Fastest, leaveOpen: true))
    {
      deflate.Write(raw);
    }

    uint a = 1;
    uint b = 0;
    foreach (byte value in raw)
    {
      a = (a + value) % 65521;
      b = (b + a) % 65521;
    }

    uint adler = (b << 16) | a;
    compressed.WriteByte((byte)(adler >> 24));
    compressed.WriteByte((byte)(adler >> 16));
    compressed.WriteByte((byte)(adler >> 8));
    compressed.WriteByte((byte)adler);
    return compressed.ToArray();
  }

  private static void WriteChunk(Stream output, string type, byte[] data)
  {
    byte[] typeBytes = Encoding.ASCII.GetBytes(type);
    Span<byte> length = stackalloc byte[4];
    WriteInt(length, 0, data.Length);
    output.Write(length);
    output.Write(typeBytes);
    output.Write(data);
    byte[] signed = new byte[4 + data.Length];
    Buffer.BlockCopy(typeBytes, 0, signed, 0, 4);
    Buffer.BlockCopy(data, 0, signed, 4, data.Length);
    Span<byte> crc = stackalloc byte[4];
    WriteUint(crc, Crc(signed));
    output.Write(crc);
  }

  private static (int Width, int Height) SizeFor(string fileName)
  {
    Match match = Regex.Match(fileName, @"(\d+)x(\d+)");
    if (match.Success)
    {
      return (int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture));
    }

    if (fileName.Contains("StoreLogo", StringComparison.OrdinalIgnoreCase))
    {
      return (50, 50);
    }

    return (44, 44);
  }

  private static int ChunkLength(byte[] data, int offset)
  {
    uint length = ReadUint(data, offset);
    if (length > int.MaxValue)
    {
      throw new InvalidDataException("The PNG chunk is too large.");
    }

    return (int)length;
  }

  private static uint ReadUint(byte[] data, int offset)
  {
    return ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) | ((uint)data[offset + 2] << 8) | data[offset + 3];
  }

  private static void WriteInt(Span<byte> destination, int offset, int value)
  {
    destination[offset] = (byte)(value >> 24);
    destination[offset + 1] = (byte)(value >> 16);
    destination[offset + 2] = (byte)(value >> 8);
    destination[offset + 3] = (byte)value;
  }

  private static void WriteUint(Span<byte> destination, uint value)
  {
    destination[0] = (byte)(value >> 24);
    destination[1] = (byte)(value >> 16);
    destination[2] = (byte)(value >> 8);
    destination[3] = (byte)value;
  }

  private static uint Crc(byte[] data)
  {
    uint crc = 0xFFFFFFFF;
    foreach (byte value in data)
    {
      crc ^= value;
      for (int bit = 0; bit < 8; bit++)
      {
        uint mask = (crc & 1) != 0 ? 0xEDB88320u : 0;
        crc = (crc >> 1) ^ mask;
      }
    }

    return ~crc;
  }

  internal sealed class RgbaImage
  {
    public RgbaImage(int width, int height, byte[] pixels)
    {
      Width = width;
      Height = height;
      Pixels = pixels;
    }

    public int Width { get; }

    public int Height { get; }

    public byte[] Pixels { get; }

    public RgbaImage Scale(int width, int height)
    {
      byte[] dest = new byte[width * height * 4];
      for (int y = 0; y < height; y++)
      {
        int sourceY = y * Height / height;
        for (int x = 0; x < width; x++)
        {
          int sourceX = x * Width / width;
          int from = (sourceY * Width + sourceX) * 4;
          int to = (y * width + x) * 4;
          dest[to] = Pixels[from];
          dest[to + 1] = Pixels[from + 1];
          dest[to + 2] = Pixels[from + 2];
          dest[to + 3] = Pixels[from + 3];
        }
      }

      return new RgbaImage(width, height, dest);
    }

    public RgbaImage Center(int width, int height)
    {
      byte[] dest = new byte[width * height * 4];
      int originX = (width - Width) / 2;
      int originY = (height - Height) / 2;
      for (int y = 0; y < Height; y++)
      {
        int destY = originY + y;
        if (destY < 0 || destY >= height)
        {
          continue;
        }

        for (int x = 0; x < Width; x++)
        {
          int destX = originX + x;
          if (destX < 0 || destX >= width)
          {
            continue;
          }

          int from = (y * Width + x) * 4;
          int to = (destY * width + destX) * 4;
          dest[to] = Pixels[from];
          dest[to + 1] = Pixels[from + 1];
          dest[to + 2] = Pixels[from + 2];
          dest[to + 3] = Pixels[from + 3];
        }
      }

      return new RgbaImage(width, height, dest);
    }
  }
}
