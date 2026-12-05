using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace SixPack.Core.Packaging;

internal static class HiveFileIcons
{
  internal readonly record struct RegisteredIcon(string LayoutRelativePath, int Selector, bool ResourceId);

  public static Dictionary<string, RegisteredIcon> Read(string hivePath)
  {
    Dictionary<string, RegisteredIcon> icons = new(StringComparer.OrdinalIgnoreCase);
    if (!File.Exists(hivePath))
    {
      return icons;
    }

    string copy = Path.Combine(Path.GetTempPath(), "sixpack-hive-" + Guid.NewGuid().ToString("n") + ".dat");
    try
    {
      File.Copy(hivePath, copy, overwrite: true);
      ReadCopy(copy, icons);
    }
    catch (IOException)
    {
    }
    catch (UnauthorizedAccessException)
    {
    }
    finally
    {
      try
      {
        if (File.Exists(copy))
        {
          File.Delete(copy);
        }
      }
      catch (IOException)
      {
      }
    }

    return icons;
  }

  private static void ReadCopy(string path, Dictionary<string, RegisteredIcon> icons)
  {
    if (Native.OROpenHive(path, out IntPtr hive) != 0)
    {
      return;
    }

    try
    {
      if (Native.OROpenKey(hive, @"REGISTRY\MACHINE\SOFTWARE\Classes", out IntPtr classes) != 0)
      {
        return;
      }

      try
      {
        for (uint index = 0; ; index++)
        {
          string? name = EnumName(classes, index);
          if (name is null)
          {
            break;
          }

          if (!name.StartsWith('.'))
          {
            continue;
          }

          string? program = ReadString(classes, name);
          if (string.IsNullOrWhiteSpace(program))
          {
            continue;
          }

          string? icon = ReadString(classes, program + @"\DefaultIcon");
          if (string.IsNullOrWhiteSpace(icon))
          {
            string? current = ReadString(classes, program + @"\CurVer");
            if (!string.IsNullOrWhiteSpace(current))
            {
              icon = ReadString(classes, current + @"\DefaultIcon");
            }
          }

          if (icon is null || !TryParse(icon, out string registered, out int selector, out bool resourceId))
          {
            continue;
          }

          string? relative = ToLayoutPath(registered);
          if (relative is null)
          {
            continue;
          }

          string extension = name[1..];
          if (extension.Length > 0 && !icons.ContainsKey(extension))
          {
            icons.Add(extension, new RegisteredIcon(relative, selector, resourceId));
          }
        }
      }
      finally
      {
        Native.ORCloseKey(classes);
      }
    }
    finally
    {
      Native.ORCloseHive(hive);
    }
  }

  private static bool TryParse(string text, out string path, out int selector, out bool resourceId)
  {
    path = "";
    selector = 0;
    resourceId = false;
    int comma = text.LastIndexOf(',');
    if (comma <= 0)
    {
      return false;
    }

    path = text[..comma].Trim().Trim('"');
    if (!int.TryParse(text[(comma + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
    {
      return false;
    }

    resourceId = value < 0;
    selector = Math.Abs(value);
    return path.Length > 0;
  }

  private static string? ToLayoutPath(string registered)
  {
    string text = registered.Replace('/', '\\');
    (string Token, string Root)[] tokens =
    [
      ("[{ProgramFilesCommonX86}{~}]", "ProgramFilesCommonX86"),
      ("[{ProgramFilesCommonX86}]", "ProgramFilesCommonX86"),
      ("[{ProgramFilesX86}{~}]", "ProgramFilesX86"),
      ("[{ProgramFilesX86}]", "ProgramFilesX86"),
      ("[{SystemX86}]", "SystemX86"),
      ("[{Windows}]", "Windows"),
    ];
    foreach ((string token, string root) in tokens)
    {
      if (!text.StartsWith(token, StringComparison.OrdinalIgnoreCase))
      {
        continue;
      }

      string rest = text[token.Length..].TrimStart('\\');
      return rest.Length == 0 ? null : Path.Combine("VFS", root, rest);
    }

    return null;
  }

  private static string? EnumName(IntPtr key, uint index)
  {
    char[] name = new char[1024];
    uint count = (uint)name.Length;
    int rc = Native.OREnumKey(key, index, name, ref count, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
    if (rc == 259)
    {
      return null;
    }

    if (rc == 234)
    {
      name = new char[count + 1];
      count = (uint)name.Length;
      rc = Native.OREnumKey(key, index, name, ref count, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
    }

    if (rc != 0)
    {
      return null;
    }

    return new string(name, 0, (int)Math.Min(count, name.Length)).TrimEnd('\0');
  }

  private static string? ReadString(IntPtr key, string subKey)
  {
    uint size = 2048;
    byte[] data = new byte[size];
    int rc = Native.ORGetValue(key, subKey, null, out uint type, data, ref size);
    if (rc == 234)
    {
      data = new byte[size];
      rc = Native.ORGetValue(key, subKey, null, out type, data, ref size);
    }

    if (rc != 0 || type is not (1 or 2))
    {
      return null;
    }

    int bytes = (int)Math.Min(size, (uint)data.Length);
    if (bytes < 2)
    {
      return "";
    }

    if (bytes % 2 == 1)
    {
      bytes--;
    }

    return Encoding.Unicode.GetString(data, 0, bytes).TrimEnd('\0').Trim();
  }

  private static class Native
  {
    [DllImport("offreg.dll", CharSet = CharSet.Unicode)]
    public static extern int OROpenHive(string path, out IntPtr hive);

    [DllImport("offreg.dll")]
    public static extern int ORCloseHive(IntPtr hive);

    [DllImport("offreg.dll", CharSet = CharSet.Unicode)]
    public static extern int OROpenKey(IntPtr hive, string subKey, out IntPtr key);

    [DllImport("offreg.dll")]
    public static extern int ORCloseKey(IntPtr key);

    [DllImport("offreg.dll", CharSet = CharSet.Unicode)]
    public static extern int OREnumKey(IntPtr key, uint index, char[] name, ref uint count, IntPtr className, IntPtr classCount, IntPtr time);

    [DllImport("offreg.dll", CharSet = CharSet.Unicode)]
    public static extern int ORGetValue(IntPtr key, string? subKey, string? value, out uint type, byte[]? data, ref uint size);
  }
}
