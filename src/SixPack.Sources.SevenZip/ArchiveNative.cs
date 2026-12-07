using System.Runtime.InteropServices;

namespace SixPack.Sources.SevenZip;

internal static class ArchiveFormats
{
  public static readonly Guid Zip = Guid.Parse("23170f69-40c1-278a-1000-000110010000");
  public static readonly Guid BZip2 = Guid.Parse("23170f69-40c1-278a-1000-000110020000");
  public static readonly Guid Rar = Guid.Parse("23170f69-40c1-278a-1000-000110030000");
  public static readonly Guid SevenZip = Guid.Parse("23170f69-40c1-278a-1000-000110070000");
  public static readonly Guid Cab = Guid.Parse("23170f69-40c1-278a-1000-000110080000");
  public static readonly Guid MsLz = Guid.Parse("23170f69-40c1-278a-1000-000110d50000");
  public static readonly Guid Xz = Guid.Parse("23170f69-40c1-278a-1000-0001100c0000");
  public static readonly Guid Rar5 = Guid.Parse("23170f69-40c1-278a-1000-000110cc0000");
  public static readonly Guid Pe = Guid.Parse("23170f69-40c1-278a-1000-000110dd0000");
  public static readonly Guid Udf = Guid.Parse("23170f69-40c1-278a-1000-000110e00000");
  public static readonly Guid Compound = Guid.Parse("23170f69-40c1-278a-1000-000110e50000");
  public static readonly Guid Wim = Guid.Parse("23170f69-40c1-278a-1000-000110e60000");
  public static readonly Guid Iso = Guid.Parse("23170f69-40c1-278a-1000-000110e70000");
  public static readonly Guid Tar = Guid.Parse("23170f69-40c1-278a-1000-000110ee0000");
  public static readonly Guid GZip = Guid.Parse("23170f69-40c1-278a-1000-000110ef0000");

  public static Guid[] ForPath(string path)
  {
    if (Path.GetExtension(path).Equals(".rar", StringComparison.OrdinalIgnoreCase))
    {
      using (FileStream stream = File.OpenRead(path))
      {
        return new[] { SniffRar(stream) };
      }
    }

    if (ArchivePaths.LooksLikeMicrosoftExpand(path))
    {
      return new[] { MsLz };
    }

    return ForExtension(Path.GetExtension(path));
  }

  public static bool IsZipContainer(string extension)
  {
    return extension.Equals(".zip", StringComparison.OrdinalIgnoreCase)
      || extension.Equals(".msix", StringComparison.OrdinalIgnoreCase)
      || extension.Equals(".appx", StringComparison.OrdinalIgnoreCase)
      || extension.Equals(".msixbundle", StringComparison.OrdinalIgnoreCase)
      || extension.Equals(".appxbundle", StringComparison.OrdinalIgnoreCase);
  }

  public static bool IsCabinetExtension(string extension)
  {
    if (extension.Equals(".cab", StringComparison.OrdinalIgnoreCase))
    {
      return true;
    }

    if (extension.Length <= 4 || !extension.StartsWith(".cab", StringComparison.OrdinalIgnoreCase))
    {
      return false;
    }

    for (int index = 4; index < extension.Length; index++)
    {
      if (!char.IsAsciiDigit(extension[index]))
      {
        return false;
      }
    }

    return true;
  }

  public static Guid[] ForExtension(string extension)
  {
    if (IsZipContainer(extension))
    {
      return new[] { Zip };
    }

    if (extension.Equals(".7z", StringComparison.OrdinalIgnoreCase))
    {
      return new[] { SevenZip };
    }

    if (extension.Equals(".iso", StringComparison.OrdinalIgnoreCase))
    {
      return new[] { Iso };
    }

    if (extension.Equals(".rar", StringComparison.OrdinalIgnoreCase))
    {
      return new[] { Rar, Rar5 };
    }

    if (IsCabinetExtension(extension))
    {
      return new[] { Cab };
    }

    if (extension.Equals(".tar", StringComparison.OrdinalIgnoreCase))
    {
      return new[] { Tar };
    }

    if (extension.Equals(".gz", StringComparison.OrdinalIgnoreCase) || extension.Equals(".tgz", StringComparison.OrdinalIgnoreCase))
    {
      return new[] { GZip };
    }

    if (extension.Equals(".bz2", StringComparison.OrdinalIgnoreCase))
    {
      return new[] { BZip2 };
    }

    if (extension.Equals(".xz", StringComparison.OrdinalIgnoreCase))
    {
      return new[] { Xz };
    }

    if (extension.Equals(".wim", StringComparison.OrdinalIgnoreCase))
    {
      return new[] { Wim };
    }

    if (extension.Equals(".img", StringComparison.OrdinalIgnoreCase))
    {
      return new[] { Iso, Udf };
    }

    if (extension.Equals(".msi", StringComparison.OrdinalIgnoreCase) || extension.Equals(".msm", StringComparison.OrdinalIgnoreCase))
    {
      return new[] { Compound };
    }

    if (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
    {
      return new[] { Pe };
    }

    return Array.Empty<Guid>();
  }

  public static Guid SniffRar(Stream stream)
  {
    long position = stream.Position;
    Span<byte> signature = stackalloc byte[8];
    int read = stream.Read(signature);
    stream.Position = position;
    if (read >= 8
      && signature[0] == 0x52
      && signature[1] == 0x61
      && signature[2] == 0x72
      && signature[3] == 0x21
      && signature[4] == 0x1A
      && signature[5] == 0x07
      && signature[6] == 0x01)
    {
      return Rar5;
    }

    return Rar;
  }
}

internal sealed class ArchiveOpenException : Exception
{
  public ArchiveOpenException(string name)
    : base($"Could not open {name}.")
  {
  }
}

internal readonly record struct ArchiveItem(string Name, bool IsFolder, bool IsEncrypted, long Size);

internal sealed class ArchiveSession : IDisposable
{
  private IInArchive? _archive;
  private InStream? _input;
  private Stream? _stream;
  private IArchiveOpenCallback? _callback;
  private readonly bool _leaveOpen;

  private ArchiveSession(IInArchive archive, Stream stream, bool leaveOpen)
  {
    _archive = archive;
    _stream = stream;
    _leaveOpen = leaveOpen;
  }

  public uint Count => _archive!.GetNumberOfItems();

  public static ArchiveSession Open(string path)
  {
    FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
    try
    {
      return Open(stream, ArchiveFormats.ForPath(path), Path.GetFileName(path), leaveOpen: false);
    }
    catch
    {
      stream.Dispose();
      throw;
    }
  }

  public static ArchiveSession Open(Stream stream, Guid[] formats, string displayName, bool leaveOpen, IArchiveOpenCallback? openCallback = null)
  {
    if (formats.Length == 0)
    {
      DisposeCallback(openCallback);
      throw new ArchiveOpenException(displayName);
    }

    Guid[] attempt = formats;
    if (formats.Length == 2 && formats[0] == ArchiveFormats.Rar && formats[1] == ArchiveFormats.Rar5)
    {
      attempt = new[] { ArchiveFormats.SniffRar(stream) };
    }

    if (openCallback is null)
    {
      foreach (Guid format in attempt)
      {
        if (format == ArchiveFormats.MsLz)
        {
          openCallback = new ArchiveNameCallback(LeafName(displayName));
          break;
        }
      }
    }

    foreach (Guid format in attempt)
    {
      IInArchive archive = SevenZipLibrary.Create(format);
      InStream input = new(stream);
      ulong check = 8L * 1024 * 1024;
      stream.Position = 0;
      int opened = archive.Open(input, ref check, openCallback);
      if (opened == 0)
      {
        ArchiveSession session = new(archive, stream, leaveOpen);
        session._input = input;
        session._callback = openCallback;
        return session;
      }

      try
      {
        archive.Close();
      }
      catch (COMException)
      {
      }

      Release(archive);
    }

    DisposeCallback(openCallback);
    throw new ArchiveOpenException(displayName);
  }

  private static string LeafName(string displayName)
  {
    int slash = displayName.LastIndexOfAny(['/', '\\']);
    return slash >= 0 ? displayName[(slash + 1)..] : displayName;
  }

  private static void DisposeCallback(IArchiveOpenCallback? openCallback)
  {
    if (openCallback is IDisposable disposable)
    {
      disposable.Dispose();
    }
  }

  public ArchiveItem GetItem(uint index)
  {
    string name = GetString(index, 3);
    bool folder = GetBool(index, 6);
    bool encrypted = GetBool(index, 15);
    long size = GetSize(index, 7);
    return new ArchiveItem(name, folder, encrypted, size);
  }

  public void Extract(uint[] indices, Func<uint, int, ISequentialOutStream?> begin, Action<uint, int> end)
  {
    if (indices.Length == 0)
    {
      return;
    }

    ExtractCallback callback = new(begin, end);
    int result = _archive!.Extract(indices, (uint)indices.Length, 0, callback);
    if (callback.Error is not null)
    {
      System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(callback.Error).Throw();
    }

    if (result == ExtractCallback.Abort)
    {
      throw new OperationCanceledException();
    }

    if (result < 0)
    {
      throw new InvalidOperationException("Could not read this archive.");
    }
  }

  public void Dispose()
  {
    IInArchive? archive = _archive;
    _archive = null;
    if (archive is not null)
    {
      try
      {
        archive.Close();
      }
      catch (COMException)
      {
      }

      Release(archive);
    }

    if (!_leaveOpen)
    {
      _stream?.Dispose();
    }

    DisposeCallback(_callback);
    _callback = null;
    _input = null;
    _stream = null;
  }

  private static void Release(object comObject)
  {
#pragma warning disable CA1416
    Marshal.ReleaseComObject(comObject);
#pragma warning restore CA1416
  }

  private string GetString(uint index, uint property)
  {
    PropVariant variant = default;
    try
    {
      _archive!.GetProperty(index, property, ref variant);
      if (variant.Vt == 8 && variant.Pointer != IntPtr.Zero)
      {
        return Marshal.PtrToStringBSTR(variant.Pointer) ?? "";
      }

      if (variant.Vt == 31 && variant.Pointer != IntPtr.Zero)
      {
        return Marshal.PtrToStringUni(variant.Pointer) ?? "";
      }

      return "";
    }
    finally
    {
      variant.Clear();
    }
  }

  private bool GetBool(uint index, uint property)
  {
    PropVariant variant = default;
    try
    {
      _archive!.GetProperty(index, property, ref variant);
      return variant.Vt == 11 && variant.Int16 != 0;
    }
    finally
    {
      variant.Clear();
    }
  }

  private long GetSize(uint index, uint property)
  {
    PropVariant variant = default;
    try
    {
      _archive!.GetProperty(index, property, ref variant);
      if (variant.Vt is 21 or 20)
      {
        if (variant.Int64 < 0)
        {
          throw new InvalidOperationException("An archive entry is larger than this build of SixPack can hash.");
        }

        return variant.Int64;
      }

      if (variant.Vt is 19 or 3)
      {
        return variant.Int32 < 0 ? 0 : variant.Int32;
      }

      return 0;
    }
    finally
    {
      variant.Clear();
    }
  }
}

internal static class SevenZipLibrary
{
  private static readonly Guid InArchiveId = Guid.Parse("23170F69-40C1-278A-0000-000600600000");
  private static readonly object Gate = new();
  private static CreateObjectDelegate? _create;

  public static string Locate()
  {
    string path = Path.Combine(AppContext.BaseDirectory, "x64", "7z.dll");
    if (!File.Exists(path))
    {
      throw new InvalidOperationException("7z.dll was not found next to SixPack.");
    }

    return path;
  }

  public static IInArchive Create(Guid format)
  {
    CreateObjectDelegate create = CreateDelegate();
    Guid classId = format;
    Guid interfaceId = InArchiveId;
    int result;
    IInArchive archive;
    lock (Gate)
    {
      result = create(ref classId, ref interfaceId, out archive!);
    }

    if (result < 0 || archive is null)
    {
      throw new InvalidOperationException("Could not open this archive.");
    }

    return archive;
  }

  private static CreateObjectDelegate CreateDelegate()
  {
    if (_create is not null)
    {
      return _create;
    }

    lock (Gate)
    {
      if (_create is null)
      {
        IntPtr library = NativeLibrary.Load(Locate());
        IntPtr export = NativeLibrary.GetExport(library, "CreateObject");
        _create = Marshal.GetDelegateForFunctionPointer<CreateObjectDelegate>(export);
      }
    }

    return _create;
  }

  [UnmanagedFunctionPointer(CallingConvention.StdCall)]
  private delegate int CreateObjectDelegate(
    ref Guid classId,
    ref Guid interfaceId,
    [MarshalAs(UnmanagedType.Interface)] out IInArchive archive);
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct PropVariant
{
  [FieldOffset(0)] public ushort Vt;
  [FieldOffset(8)] public IntPtr Pointer;
  [FieldOffset(8)] public short Int16;
  [FieldOffset(8)] public int Int32;
  [FieldOffset(8)] public long Int64;

  [DllImport("ole32.dll")]
  private static extern int PropVariantClear(ref PropVariant variant);

  public void Clear()
  {
    if (Vt == 0)
    {
      return;
    }

    PropVariantClear(ref this);
  }
}

[ComImport]
[Guid("23170F69-40C1-278A-0000-000300030000")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IInStream
{
  [PreserveSig]
  int Read(IntPtr data, uint size, IntPtr processedSize);

  [PreserveSig]
  int Seek(long offset, uint seekOrigin, IntPtr newPosition);
}

[ComImport]
[Guid("23170F69-40C1-278A-0000-000300020000")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISequentialOutStream
{
  [PreserveSig]
  unsafe int Write(IntPtr data, uint size, IntPtr processedSize);
}

[ComImport]
[Guid("23170F69-40C1-278A-0000-000600200000")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IArchiveExtractCallback
{
  void SetTotal(ulong total);

  void SetCompleted(ref ulong completeValue);

  [PreserveSig]
  int GetStream(uint index, [MarshalAs(UnmanagedType.Interface)] out ISequentialOutStream? outStream, int askExtractMode);

  void PrepareOperation(int askExtractMode);

  void SetOperationResult(int operationResult);
}

[ComImport]
[Guid("23170F69-40C1-278A-0000-000600100000")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IArchiveOpenCallback
{
  void SetTotal(IntPtr files, IntPtr bytes);

  void SetCompleted(IntPtr files, IntPtr bytes);
}

[ComImport]
[Guid("23170F69-40C1-278A-0000-000600300000")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IArchiveOpenVolumeCallback
{
  [PreserveSig]
  int GetProperty(uint propertyId, ref PropVariant value);

  [PreserveSig]
  int GetStream([MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.Interface)] out IInStream? stream);
}

[ComImport]
[Guid("23170F69-40C1-278A-0000-000600600000")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IInArchive
{
  [PreserveSig]
  int Open(IInStream stream, ref ulong maxCheckStartPosition, [MarshalAs(UnmanagedType.Interface)] IArchiveOpenCallback? openCallback);

  void Close();

  uint GetNumberOfItems();

  void GetProperty(uint index, uint propId, ref PropVariant value);

  [PreserveSig]
  int Extract(
    [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] uint[] indices,
    uint numItems,
    int testMode,
    [MarshalAs(UnmanagedType.Interface)] IArchiveExtractCallback extractCallback);
}

internal sealed class InStream : IInStream
{
  private readonly Stream _stream;

  public InStream(Stream stream)
  {
    _stream = stream;
  }

  public unsafe int Read(IntPtr data, uint size, IntPtr processedSize)
  {
    int read = _stream.Read(new Span<byte>((void*)data, (int)size));
    if (processedSize != IntPtr.Zero)
    {
      Marshal.WriteInt32(processedSize, read);
    }

    return 0;
  }

  public int Seek(long offset, uint seekOrigin, IntPtr newPosition)
  {
    long position = _stream.Seek(offset, (SeekOrigin)seekOrigin);
    if (newPosition != IntPtr.Zero)
    {
      Marshal.WriteInt64(newPosition, position);
    }

    return 0;
  }
}

internal sealed class StreamOut : ISequentialOutStream
{
  private readonly Stream _stream;

  public StreamOut(Stream stream)
  {
    _stream = stream;
  }

  public unsafe int Write(IntPtr data, uint size, IntPtr processedSize)
  {
    _stream.Write(new ReadOnlySpan<byte>((void*)data, (int)size));
    if (processedSize != IntPtr.Zero)
    {
      Marshal.WriteInt32(processedSize, (int)size);
    }

    return 0;
  }
}

internal sealed class ExtractCallback : IArchiveExtractCallback
{
  public const int Abort = unchecked((int)0x80004004);
  private readonly Func<uint, int, ISequentialOutStream?> _begin;
  private readonly Action<uint, int> _end;
  private uint _index;
  private bool _active;

  public Exception? Error { get; private set; }

  public ExtractCallback(Func<uint, int, ISequentialOutStream?> begin, Action<uint, int> end)
  {
    _begin = begin;
    _end = end;
  }

  public void SetTotal(ulong total)
  {
  }

  public void SetCompleted(ref ulong completeValue)
  {
  }

  public int GetStream(uint index, out ISequentialOutStream? outStream, int askExtractMode)
  {
    _active = false;
    outStream = null;
    if (askExtractMode != 0)
    {
      return 0;
    }

    try
    {
      outStream = _begin(index, askExtractMode);
      _index = index;
      _active = outStream is not null;
      return 0;
    }
    catch (OperationCanceledException)
    {
      outStream = null;
      return Abort;
    }
    catch (Exception ex)
    {
      Error ??= ex;
      outStream = null;
      return Abort;
    }
  }

  public void PrepareOperation(int askExtractMode)
  {
  }

  public void SetOperationResult(int operationResult)
  {
    if (!_active)
    {
      return;
    }

    _active = false;
    try
    {
      _end(_index, operationResult);
    }
    catch (Exception ex)
    {
      Error ??= ex;
    }
  }
}

internal readonly record struct CabLink(ushort SetId, ushort Index, string Previous, string Next)
{
  public bool IsChained => Previous.Length > 0 || Next.Length > 0;
}

internal static class CabLinkReader
{
  public static bool TryReadFile(string path, out CabLink link)
  {
    using (FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
    {
      return TryRead(stream, out link);
    }
  }

  public static bool TryRead(Stream stream, out CabLink link)
  {
    link = default;
    if (!stream.CanSeek)
    {
      return false;
    }

    long position = stream.Position;
    try
    {
      byte[] buffer = new byte[512];
      int read = stream.Read(buffer);
      if (read < 36 || buffer[0] != (byte)'M' || buffer[1] != (byte)'S' || buffer[2] != (byte)'C' || buffer[3] != (byte)'F')
      {
        return false;
      }

      ushort flags = BitConverter.ToUInt16(buffer, 30);
      ushort setId = BitConverter.ToUInt16(buffer, 32);
      ushort index = BitConverter.ToUInt16(buffer, 34);
      int cursor = 36;
      if ((flags & 4) != 0)
      {
        if (read < cursor + 4)
        {
          return false;
        }

        int reserved = BitConverter.ToUInt16(buffer, cursor);
        cursor += 4 + reserved;
      }

      string previous = "";
      string next = "";
      if ((flags & 1) != 0)
      {
        if (!ReadString(buffer, read, ref cursor, out previous) || !ReadString(buffer, read, ref cursor, out _))
        {
          return false;
        }
      }

      if ((flags & 2) != 0 && !ReadString(buffer, read, ref cursor, out next))
      {
        return false;
      }

      link = new CabLink(setId, index, previous, next);
      return true;
    }
    finally
    {
      stream.Position = position;
    }
  }

  private static bool ReadString(byte[] buffer, int length, ref int cursor, out string value)
  {
    value = "";
    if (cursor >= length)
    {
      return false;
    }

    int end = cursor;
    while (end < length && buffer[end] != 0)
    {
      end++;
    }

    if (end >= length)
    {
      return false;
    }

    value = System.Text.Encoding.ASCII.GetString(buffer, cursor, end - cursor);
    cursor = end + 1;
    return true;
  }
}

[ComVisible(true)]
internal sealed class CabVolumeCallback : IArchiveOpenCallback, IArchiveOpenVolumeCallback, IDisposable
{
  private readonly string _directory;
  private readonly List<Stream> _streams = [];
  private readonly List<InStream> _wrappers = [];
  private bool _disposed;

  public CabVolumeCallback(string directory)
  {
    _directory = directory;
  }

  public void SetTotal(IntPtr files, IntPtr bytes)
  {
  }

  public void SetCompleted(IntPtr files, IntPtr bytes)
  {
  }

  public int GetProperty(uint propertyId, ref PropVariant value)
  {
    value = default;
    return 0;
  }

  public int GetStream(string name, out IInStream? stream)
  {
    stream = null;
    if (_disposed || string.IsNullOrEmpty(name))
    {
      return 1;
    }

    string fileName = Path.GetFileName(name.Replace('/', Path.DirectorySeparatorChar));
    string path = Path.Combine(_directory, fileName);
    if (!File.Exists(path))
    {
      return 1;
    }

    FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
    InStream wrapper = new(file);
    _streams.Add(file);
    _wrappers.Add(wrapper);
    stream = wrapper;
    return 0;
  }

  public void Dispose()
  {
    if (_disposed)
    {
      return;
    }

    _disposed = true;
    foreach (Stream stream in _streams)
    {
      stream.Dispose();
    }

    _streams.Clear();
  }
}

[ComVisible(true)]
internal sealed class ArchiveNameCallback : IArchiveOpenCallback, IArchiveOpenVolumeCallback, IDisposable
{
  private readonly string _name;

  public ArchiveNameCallback(string name)
  {
    _name = name;
  }

  public void SetTotal(IntPtr files, IntPtr bytes)
  {
  }

  public void SetCompleted(IntPtr files, IntPtr bytes)
  {
  }

  public int GetProperty(uint propertyId, ref PropVariant value)
  {
    value = default;
    if (propertyId == 4 && _name.Length > 0)
    {
      value.Vt = 8;
      value.Pointer = Marshal.StringToBSTR(_name);
    }

    return 0;
  }

  public int GetStream(string name, out IInStream? stream)
  {
    stream = null;
    return 1;
  }

  public void Dispose()
  {
  }
}
