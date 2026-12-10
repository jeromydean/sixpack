using System.Runtime.InteropServices;
using SixPack.Core.Options;

namespace SixPack.Core.Packaging;

internal static class OptionalRegistry
{
  public static bool ContainsKey(string hivePath, string subKey)
  {
    if (Native.OROpenHive(hivePath, out IntPtr hive) != 0)
    {
      return false;
    }

    try
    {
      if (Native.OROpenKey(hive, subKey, out IntPtr key) != 0)
      {
        return false;
      }

      Native.ORCloseKey(key);
      return true;
    }
    finally
    {
      Native.ORCloseHive(hive);
    }
  }

  public static void Remove(string hivePath, IReadOnlyList<OptionRegistryKey> keys)
  {
    if (keys.Count == 0)
    {
      return;
    }

    string saved = hivePath + ".new";
    if (File.Exists(saved))
    {
      File.Delete(saved);
    }

    if (Native.OROpenHive(hivePath, out IntPtr hive) != 0)
    {
      throw new InvalidOperationException("The package registry could not be opened.");
    }

    bool wrote = false;
    try
    {
      Dictionary<string, List<string>> byRoot = new(StringComparer.OrdinalIgnoreCase);
      foreach (OptionRegistryKey key in keys)
      {
        if (!byRoot.TryGetValue(key.RootKey, out List<string>? subKeys))
        {
          subKeys = [];
          byRoot.Add(key.RootKey, subKeys);
        }

        subKeys.Add(key.SubKey);
      }

      foreach ((string root, List<string> subKeys) in byRoot)
      {
        if (Native.OROpenKey(hive, root, out IntPtr rootKey) != 0)
        {
          throw new InvalidOperationException($"The package registry has no {root} key.");
        }

        try
        {
          foreach (string subKey in subKeys)
          {
            DeleteTree(rootKey, subKey);
          }
        }
        finally
        {
          Native.ORCloseKey(rootKey);
        }
      }

      int saveCode = Native.ORSaveHive(hive, saved, 6, 1);
      if (saveCode != 0)
      {
        throw new InvalidOperationException($"The package registry could not be saved ({saveCode}).");
      }

      wrote = true;
    }
    finally
    {
      Native.ORCloseHive(hive);
      if (!wrote && File.Exists(saved))
      {
        File.Delete(saved);
      }
    }

    File.Move(saved, hivePath, overwrite: true);
  }

  public static void Set(string hivePath, IReadOnlyList<OptionRegistryValue> values)
  {
    if (values.Count == 0)
    {
      return;
    }

    string saved = hivePath + ".new";
    if (File.Exists(saved))
    {
      File.Delete(saved);
    }

    if (Native.OROpenHive(hivePath, out IntPtr hive) != 0)
    {
      throw new InvalidOperationException("The package registry could not be opened.");
    }

    bool wrote = false;
    try
    {
      foreach (OptionRegistryValue value in values)
      {
        if (Native.OROpenKey(hive, value.Key, out IntPtr key) != 0)
        {
          throw new InvalidOperationException($"The package registry has no {value.Key} key.");
        }

        try
        {
          byte[]? data = value.Data.Length == 0 ? null : value.Data;
          int code = Native.ORSetValue(key, value.Name, value.Type, data, (uint)value.Data.Length);
          if (code != 0)
          {
            throw new InvalidOperationException($"The package registry value {value.Name} could not be written ({code}).");
          }
        }
        finally
        {
          Native.ORCloseKey(key);
        }
      }

      int saveCode = Native.ORSaveHive(hive, saved, 6, 1);
      if (saveCode != 0)
      {
        throw new InvalidOperationException($"The package registry could not be saved ({saveCode}).");
      }

      wrote = true;
    }
    finally
    {
      Native.ORCloseHive(hive);
      if (!wrote && File.Exists(saved))
      {
        File.Delete(saved);
      }
    }

    File.Move(saved, hivePath, overwrite: true);
  }

  public static bool TryRead(string hivePath, string keyPath, string name, out uint type, out byte[] data)
  {
    type = 0;
    data = [];
    if (Native.OROpenHive(hivePath, out IntPtr hive) != 0)
    {
      return false;
    }

    try
    {
      if (Native.OROpenKey(hive, keyPath, out IntPtr key) != 0)
      {
        return false;
      }

      try
      {
        uint size = 0;
        int code = Native.ORGetValue(key, null, name, out type, null, ref size);
        if (code == 2)
        {
          return false;
        }

        if (code != 0 && code != 234)
        {
          return false;
        }

        if (size == 0)
        {
          data = [];
          return code == 0;
        }

        byte[] buffer = new byte[size];
        code = Native.ORGetValue(key, null, name, out type, buffer, ref size);
        if (code != 0)
        {
          return false;
        }

        if (size == buffer.Length)
        {
          data = buffer;
        }
        else
        {
          data = buffer[..(int)size];
        }

        return true;
      }
      finally
      {
        Native.ORCloseKey(key);
      }
    }
    finally
    {
      Native.ORCloseHive(hive);
    }
  }

  private static void DeleteTree(IntPtr parent, string path)
  {
    if (Native.OROpenKey(parent, path, out IntPtr key) != 0)
    {
      return;
    }

    List<string> children = [];
    for (uint index = 0; ; index++)
    {
      string? name = EnumName(key, index);
      if (name is null)
      {
        break;
      }

      children.Add(name);
    }

    Native.ORCloseKey(key);
    foreach (string child in children)
    {
      DeleteTree(parent, path + "\\" + child);
    }

    int code = Delete(parent, path);
    if (code != 0 && code != 2)
    {
      throw new InvalidOperationException($"An optional registry key could not be removed ({code}).");
    }
  }

  private static int Delete(IntPtr parent, string path)
  {
    int slash = path.LastIndexOf('\\');
    if (slash < 0)
    {
      return Native.ORDeleteKey(parent, path);
    }

    string owner = path[..slash];
    string name = path[(slash + 1)..];
    if (Native.OROpenKey(parent, owner, out IntPtr ownerKey) != 0)
    {
      return 2;
    }

    try
    {
      return Native.ORDeleteKey(ownerKey, name);
    }
    finally
    {
      Native.ORCloseKey(ownerKey);
    }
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
    public static extern int ORDeleteKey(IntPtr key, string subKey);

    [DllImport("offreg.dll", CharSet = CharSet.Unicode)]
    public static extern int ORSetValue(IntPtr key, string name, uint type, byte[]? data, uint size);

    [DllImport("offreg.dll", CharSet = CharSet.Unicode)]
    public static extern int ORGetValue(IntPtr key, string? subKey, string? value, out uint type, byte[]? data, ref uint size);

    [DllImport("offreg.dll", CharSet = CharSet.Unicode)]
    public static extern int ORSaveHive(IntPtr hive, string path, uint major, uint minor);
  }
}
