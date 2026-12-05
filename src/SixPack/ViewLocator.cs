using Avalonia.Controls;
using Avalonia.Controls.Templates;
using SixPack.ViewModels;

namespace SixPack;

public class ViewLocator : IDataTemplate
{
  public Control? Build(object? param)
  {
    if (param is null)
    {
      return null;
    }

    string name = param.GetType().FullName!
      .Replace(".ViewModels.", ".Views.", StringComparison.Ordinal)
      .Replace("ViewModel", "View", StringComparison.Ordinal);
    Type? type = Type.GetType(name);

    if (type is not null)
    {
      return (Control)Activator.CreateInstance(type)!;
    }

    return new TextBlock { Text = "Not Found: " + name };
  }

  public bool Match(object? data)
  {
    return data is ViewModelBase;
  }
}
