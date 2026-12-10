using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using SpaceTree.Core;

namespace SpaceTree.App;

public partial class MainWindow
{
    private void About_Click(object sender, RoutedEventArgs e)
    {
        // Release builds stamp the tag's version (-p:Version=...) into the informational version.
        var version = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        MessageBox.Show(
            this,
            AppInfo.AboutText(version, RuntimeInformation.FrameworkDescription),
            "About " + AppInfo.Name,
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }
}
