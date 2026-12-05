namespace SixPack.Core.Packaging;

public interface IPackageBuilder
{
  PackageBuildResult Build(PackageBuildRequest request, IProgress<string>? progress = null);
}
