using System.Diagnostics;
using System.Text;

namespace SixPack.Core.Packaging;

public static class SourceSafeDatabase
{
  public readonly record struct Result(bool Ran, bool Created, string Message);

  private static readonly string[] RootFiles =
  [
    "um.dat",
    "version.dat",
    "names.dat",
    "rights.dat",
    "rights.bak",
    "status.dat",
    "aaaaaaaa.cnt",
    "ddcerr.log",
  ];

  public static Result TryCreate(string layout)
  {
    string vss = Path.Combine(layout, "VFS", "ProgramFilesX86", "Microsoft Visual Studio", "Common", "VSS");
    string win32 = Path.Combine(vss, "win32");
    string mkss = Path.Combine(win32, "MKSS.EXE");
    string ddconv = Path.Combine(win32, "DDCONV.EXE");
    string data = Path.Combine(vss, "data");
    if (!File.Exists(mkss) || !File.Exists(ddconv) || !Directory.Exists(data))
    {
      return new Result(false, false, "");
    }

    string temp = Path.Combine(Path.GetTempPath(), "sixpack-vss-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(temp);
    try
    {
      if (Run(mkss, win32, temp) != 0)
      {
        return new Result(true, false, "MKSS did not create a SourceSafe database.");
      }

      if (Run(ddconv, win32, temp) != 0)
      {
        return new Result(true, false, "DDCONV did not convert the SourceSafe database to version 6.");
      }

      string versionPath = Path.Combine(temp, "version.dat");
      byte[] version = File.Exists(versionPath) ? File.ReadAllBytes(versionPath) : [];
      if (version.Length < 2 || version[0] != 6 || version[1] != 0)
      {
        return new Result(true, false, "The SourceSafe database is not version 6.");
      }

      byte[] users = File.ReadAllBytes(Path.Combine(temp, "um.dat"));
      string header = Encoding.ASCII.GetString(users, 0, Math.Min(users.Length, 24));
      if (!header.StartsWith("UserManagement@Microsoft", StringComparison.Ordinal))
      {
        return new Result(true, false, "The SourceSafe user file is not the version 6 format.");
      }

      foreach (string name in RootFiles)
      {
        File.Copy(Path.Combine(temp, name), Path.Combine(data, name), overwrite: true);
      }

      string project = Path.Combine(data, "a");
      Directory.CreateDirectory(project);
      File.Copy(Path.Combine(temp, "a", "aaaaaaaa"), Path.Combine(project, "aaaaaaaa"), overwrite: true);
      File.Copy(Path.Combine(temp, "a", "aaaaaaaa.a"), Path.Combine(project, "aaaaaaaa.a"), overwrite: true);
      return new Result(true, true, "SourceSafe 6 database created. The root project is empty.");
    }
    catch (IOException ex)
    {
      return new Result(true, false, ex.Message);
    }
    catch (UnauthorizedAccessException ex)
    {
      return new Result(true, false, ex.Message);
    }
    finally
    {
      try
      {
        Directory.Delete(temp, recursive: true);
      }
      catch (IOException)
      {
      }
    }
  }

  private static int Run(string exe, string workingDirectory, string dataPath)
  {
    ProcessStartInfo info = new()
    {
      FileName = exe,
      WorkingDirectory = workingDirectory,
      UseShellExecute = false,
      CreateNoWindow = true,
      RedirectStandardOutput = true,
      RedirectStandardError = true,
    };
    info.ArgumentList.Add(dataPath);
    using Process process = Process.Start(info) ?? throw new InvalidOperationException("Could not start " + Path.GetFileName(exe) + ".");
    process.StandardOutput.ReadToEnd();
    process.StandardError.ReadToEnd();
    process.WaitForExit();
    return process.ExitCode;
  }
}
