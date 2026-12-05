using System.Text;

namespace SixPack.Core.Matching;

public static class ReadmeShortcut
{
  public const string Target = @"C:\Program Files (x86)\Microsoft Visual Studio\READMESS.HTM";

  public const string Description = "Visual SourceSafe Readme";

  public static byte[] Create()
  {
    byte[] path = Encoding.ASCII.GetBytes(Target + "\0");
    byte[] volume = new byte[17];
    BitConverter.GetBytes(17).CopyTo(volume, 0);
    BitConverter.GetBytes(3).CopyTo(volume, 4);
    BitConverter.GetBytes(16).CopyTo(volume, 12);

    int headerSize = 0x1C;
    int volumeOffset = headerSize;
    int localOffset = volumeOffset + volume.Length;
    int suffixOffset = localOffset + path.Length;
    int linkInfoSize = suffixOffset + 1;
    byte[] info = new byte[linkInfoSize];
    BitConverter.GetBytes(linkInfoSize).CopyTo(info, 0);
    BitConverter.GetBytes(headerSize).CopyTo(info, 4);
    BitConverter.GetBytes(1).CopyTo(info, 8);
    BitConverter.GetBytes(volumeOffset).CopyTo(info, 12);
    BitConverter.GetBytes(localOffset).CopyTo(info, 16);
    BitConverter.GetBytes(suffixOffset).CopyTo(info, 24);
    volume.CopyTo(info, volumeOffset);
    path.CopyTo(info, localOffset);

    byte[] description = Encoding.Unicode.GetBytes(Description);
    byte[] file = new byte[76 + info.Length + 2 + description.Length + 4];
    BitConverter.GetBytes(0x4C).CopyTo(file, 0);
    byte[] clsid =
    [
      0x01, 0x14, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00,
      0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46,
    ];
    clsid.CopyTo(file, 4);
    BitConverter.GetBytes(0x02 | 0x04 | 0x80).CopyTo(file, 0x14);
    BitConverter.GetBytes(0x20).CopyTo(file, 0x18);
    BitConverter.GetBytes(1).CopyTo(file, 0x3C);
    info.CopyTo(file, 0x4C);
    int text = 0x4C + info.Length;
    BitConverter.GetBytes((ushort)Description.Length).CopyTo(file, text);
    description.CopyTo(file, text + 2);
    return file;
  }
}
