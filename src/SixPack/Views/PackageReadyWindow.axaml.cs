using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace SixPack.Views;

public partial class PackageReadyWindow : Window
{
  private string _packagePath = "";

  public PackageReadyWindow()
  {
    InitializeComponent();
  }

  public void SetPackage(string packagePath, bool signed)
  {
    _packagePath = packagePath;
    PathBox.Text = packagePath;
    Detail.Text = signed
      ? "You can install it now. Windows installs it after the certificate is trusted on this machine."
      : "Sign it before installing. The packed file is here.";
  }

  private void OnOpenFolder(object? sender, RoutedEventArgs e)
  {
    ProcessStartInfo info = new()
    {
      FileName = "explorer.exe",
      Arguments = "/select,\"" + _packagePath + "\"",
      UseShellExecute = true,
    };
    Process.Start(info);
  }

  private void OnClose(object? sender, RoutedEventArgs e)
  {
    Close();
  }
}
