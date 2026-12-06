using System.Globalization;

namespace SixPack.Core.Packaging;

public static class PackageVersion
{
  public const string Default = "1.0.0.0";

  public static string Normalize(string? version)
  {
    if (string.IsNullOrWhiteSpace(version))
    {
      throw new ArgumentException("The package version is required. Use four numbers, such as 1.0.0.1.");
    }

    string[] parts = version.Trim().Split('.');
    if (parts.Length != 4)
    {
      throw new ArgumentException("The package version needs four numbers, such as 1.0.0.1.");
    }

    ushort[] numbers = new ushort[4];
    for (int index = 0; index < 4; index++)
    {
      if (!ushort.TryParse(parts[index].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out numbers[index]))
      {
        throw new ArgumentException("Each part of the package version is a number from 0 through 65535.");
      }
    }

    if (numbers[0] == 0 && numbers[1] == 0 && numbers[2] == 0 && numbers[3] == 0)
    {
      throw new ArgumentException("The package version cannot be 0.0.0.0.");
    }

    return string.Create(CultureInfo.InvariantCulture, $"{numbers[0]}.{numbers[1]}.{numbers[2]}.{numbers[3]}");
  }
}
