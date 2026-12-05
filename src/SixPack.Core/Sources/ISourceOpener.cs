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

public interface ISourceOpener
{
  SourceDescription Describe(string path);

  IReadOnlyList<SourceFile> List(string path);

  Stream OpenRead(string path, string relativePath);
}
