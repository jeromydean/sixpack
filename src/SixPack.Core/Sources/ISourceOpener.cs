namespace SixPack.Core.Sources;

public enum SourceKind
{
  Directory,
  Archive,
  Missing,
  Unknown,
}

public sealed record SourceDescription(string Path, SourceKind Kind, string Format);

public sealed record SourceFile(string RelativePath, long Size);

public enum SourceReadNotice
{
  File,
  Archive,
}

public interface ISourceOpener
{
  SourceDescription Describe(string path);

  IReadOnlyList<SourceFile> List(string path);

  Stream OpenRead(string path, string relativePath);

  void ReadEach<T>(string path, Func<SourceFile, Stream, T> read, Action<SourceFile, T> collect, Action<SourceFile, SourceReadNotice>? starting = null, CancellationToken cancellationToken = default);

  void ReadEach(string path, Action<SourceFile, Stream> consume, Action<SourceFile, SourceReadNotice>? starting = null)
  {
    object gate = new();
    ReadEach<int>(path, (file, stream) =>
    {
      lock (gate)
      {
        consume(file, stream);
      }

      return 0;
    }, static (_, _) => { }, starting);
  }
}
