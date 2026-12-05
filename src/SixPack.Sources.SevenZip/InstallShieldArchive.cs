namespace SixPack.Sources.SevenZip;

internal enum InstallShieldKind
{
  None,
  Z,
  Installer,
}

internal readonly record struct InstallShieldMember(string Name, long Offset, int CompressedSize, int UncompressedSize, bool Stored, bool Split);

// InstallShield 3 Z archives (.Z).
// The archive layout is a C# translation of unshieldv3 by Wolfgang Frisch, with changes.
// Copyright (c) 2019 Wolfgang Frisch <wfrisch@riseup.net>
// Licensed under the Apache License, Version 2.0. See third-party/unshieldv3/LICENSE.
// Each file record's directory id is read the way Deark's is_z module reads it.
// Copyright (C) 2021 Jason Summers. Licensed under Deark's MIT terms. See third-party/deark/COPYING.
internal static class InstallShieldArchive
{
  private const int MaxMembers = 100_000;
  private const int MaxDirectories = 10_000;
  private const int MaxMemberBytes = 512 * 1024 * 1024;

  public static InstallShieldKind Detect(Stream stream)
  {
    long position = stream.Position;
    byte[] header = new byte[8];
    int read = stream.Read(header, 0, header.Length);
    stream.Position = position;
    if (InstallShieldSignatures.StartsWith(header.AsSpan(0, read), InstallShieldSignatures.Z))
    {
      return InstallShieldKind.Z;
    }

    if (InstallShieldSignatures.StartsWith(header.AsSpan(0, read), InstallShieldSignatures.Installer))
    {
      return InstallShieldKind.Installer;
    }

    return InstallShieldKind.None;
  }

  public static IReadOnlyList<InstallShieldMember> Read(Stream stream, InstallShieldKind kind)
  {
    stream.Position = 0;
    return kind == InstallShieldKind.Installer ? ReadInstaller(stream) : ReadZ(stream);
  }

  public static byte[] ReadBytes(Stream stream, InstallShieldMember member)
  {
    if (member.Split)
    {
      throw new InvalidOperationException($"InstallShield file continues on another volume: {member.Name}");
    }

    if (member.Offset < 0 || member.CompressedSize < 0 || member.Offset > stream.Length - member.CompressedSize)
    {
      throw new InvalidOperationException($"InstallShield file is outside the archive: {member.Name}");
    }

    byte[] compressed = new byte[member.CompressedSize];
    stream.Position = member.Offset;
    ReadExact(stream, compressed);
    if (member.Stored)
    {
      return compressed;
    }

    byte[] plain = PkwareBlast.Decompress(compressed);
    if (plain.Length != member.UncompressedSize)
    {
      throw new InvalidOperationException($"InstallShield file {member.Name} expanded to {plain.Length} bytes.");
    }

    return plain;
  }

  private static List<InstallShieldMember> ReadZ(Stream stream)
  {
    byte[] header = new byte[55];
    ReadExact(stream, header);
    if (!InstallShieldSignatures.StartsWith(header, InstallShieldSignatures.Z))
    {
      throw new InvalidOperationException("Could not open this InstallShield archive.");
    }

    int fileCount = ReadUInt16(header, 12);
    int directoryCount = ReadUInt16(header, 49);
    uint directoryAt = ReadUInt32(header, 41);
    uint filesAt = ReadUInt32(header, 51);
    if (fileCount < 0 || fileCount > MaxMembers || directoryCount < 0 || directoryCount > MaxDirectories)
    {
      throw new InvalidOperationException("Could not open this InstallShield archive.");
    }

    stream.Position = directoryAt;
    List<string> directories = [];
    for (int index = 0; index < directoryCount; index++)
    {
      long start = stream.Position;
      _ = ReadUInt16(stream);
      int segment = ReadUInt16(stream);
      int nameLength = ReadUInt16(stream);
      if (segment < 6 + nameLength || nameLength > 4096)
      {
        throw new InvalidOperationException("Could not open this InstallShield archive.");
      }

      byte[] name = new byte[nameLength];
      ReadExact(stream, name);
      directories.Add(Decode(name).Replace('\\', '/').Trim('/'));
      int consumed = (int)(stream.Position - start);
      if (consumed > segment)
      {
        throw new InvalidOperationException("Could not open this InstallShield archive.");
      }

      stream.Position = start + segment;
    }

    stream.Position = filesAt;
    List<InstallShieldMember> members = [];
    for (int index = 0; index < fileCount; index++)
    {
      long start = stream.Position;
      _ = ReadByte(stream);
      int directoryId = ReadUInt16(stream);
      int uncompressed = ReadSize(stream);
      int compressed = ReadSize(stream);
      long offset = ReadUInt32(stream);
      _ = ReadUInt32(stream);
      _ = ReadUInt32(stream);
      int segment = ReadUInt16(stream);
      int attributes = ReadByte(stream);
      bool split = ReadByte(stream) != 0;
      _ = ReadByte(stream);
      _ = ReadByte(stream);
      int nameLength = ReadByte(stream);
      if (segment < 30 + nameLength || directoryId < 0 || directoryId >= directories.Count)
      {
        throw new InvalidOperationException("Could not open this InstallShield archive.");
      }

      byte[] name = new byte[nameLength];
      ReadExact(stream, name);
      string fileName = Decode(name).Replace('\\', '/').Trim('/');
      string directory = directories[directoryId];
      string fullName = directory.Length == 0 ? fileName : directory + "/" + fileName;
      members.Add(new InstallShieldMember(ArchivePaths.Normalize(fullName), offset, compressed, uncompressed, (attributes & 0x10) != 0, split));
      stream.Position = start + segment;
    }

    return members;
  }

  // InstallShield installer archive (_inst32i.ex_ and the same layout under other names).
  // C# translation of Deark's is_instarch module, with changes.
  // Copyright (C) 2021 Jason Summers. Licensed under Deark's MIT terms. See third-party/deark/COPYING.
  private static List<InstallShieldMember> ReadInstaller(Stream stream)
  {
    byte[] signature = new byte[6];
    ReadExact(stream, signature);
    if (!InstallShieldSignatures.StartsWith(signature, InstallShieldSignatures.Installer))
    {
      throw new InvalidOperationException("Could not open this InstallShield archive.");
    }

    stream.Position = 78;
    int count = ReadUInt16(stream);
    if (count < 0 || count > MaxMembers)
    {
      throw new InvalidOperationException("Could not open this InstallShield archive.");
    }

    stream.Position = 82;
    List<InstallShieldMember> members = [];
    for (int index = 0; index < count; index++)
    {
      long offset = ReadUInt32(stream);
      int compressed = ReadSize(stream);
      int uncompressed = ReadSize(stream);
      stream.Position += 8;
      int nameLength = ReadUInt16(stream);
      if (nameLength < 0 || nameLength > 4096)
      {
        throw new InvalidOperationException("Could not open this InstallShield archive.");
      }

      byte[] name = new byte[nameLength];
      ReadExact(stream, name);
      int otherLength = ReadUInt16(stream);
      if (otherLength < 0 || stream.Position > stream.Length - otherLength)
      {
        throw new InvalidOperationException("Could not open this InstallShield archive.");
      }

      stream.Position += otherLength;
      members.Add(new InstallShieldMember(ArchivePaths.Normalize(Decode(name).Replace('\\', '/')), offset, compressed, uncompressed, false, false));
    }

    return members;
  }

  private static int ReadSize(Stream stream)
  {
    uint size = ReadUInt32(stream);
    if (size > MaxMemberBytes)
    {
      throw new InvalidOperationException("Could not open this InstallShield archive.");
    }

    return (int)size;
  }

  private static string Decode(byte[] name)
  {
    return System.Text.Encoding.Latin1.GetString(name);
  }

  private static int ReadByte(Stream stream)
  {
    int value = stream.ReadByte();
    if (value < 0)
    {
      throw new InvalidOperationException("Could not open this InstallShield archive.");
    }

    return value;
  }

  private static int ReadUInt16(Stream stream)
  {
    byte[] data = new byte[2];
    ReadExact(stream, data);
    return data[0] | (data[1] << 8);
  }

  private static uint ReadUInt32(Stream stream)
  {
    byte[] data = new byte[4];
    ReadExact(stream, data);
    return (uint)(data[0] | (data[1] << 8) | (data[2] << 16) | (data[3] << 24));
  }

  private static int ReadUInt16(byte[] data, int offset)
  {
    return data[offset] | (data[offset + 1] << 8);
  }

  private static uint ReadUInt32(byte[] data, int offset)
  {
    return (uint)(data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24));
  }

  private static void ReadExact(Stream stream, byte[] data)
  {
    int offset = 0;
    while (offset < data.Length)
    {
      int read = stream.Read(data, offset, data.Length - offset);
      if (read == 0)
      {
        throw new InvalidOperationException("Could not open this InstallShield archive.");
      }

      offset += read;
    }
  }
}
