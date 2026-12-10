namespace SixPack.Core.Packaging;

public sealed record PackageBuildRequest(
  IReadOnlyList<string> SourcePaths,
  string OutputDirectory,
  string? Publisher = null,
  string? PfxPath = null,
  string? PfxPassword = null,
  bool Pack = true,
  string? PsfDirectory = null,
  string? Version = null,
  IReadOnlyCollection<string>? EnabledOptions = null);
