namespace SixPack.Core.Packaging;

public sealed record PackageProgress(string Text, bool IsError = false, bool Headline = false);

public interface IPackageBuilder
{
  PackageBuildResult Build(PackageBuildRequest request, IProgress<PackageProgress>? progress = null);
}
