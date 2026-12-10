using System.Windows;
using System.Windows.Controls;
using SpaceTree.Core;

namespace SpaceTree.App;

/// <summary>The small window shown before a tree export: "Folders only" (off by default).</summary>
internal static class ExportOptionsWindow
{
    /// <returns>Whether to export folders only, or null when the user cancelled.</returns>
    public static bool? Ask(Window owner)
    {
        var foldersOnly = new CheckBox { Content = "Folders only", IsChecked = false };
        var ok = new Button { Content = "Export", MinWidth = 80, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var cancel = new Button { Content = "Cancel", MinWidth = 80, IsCancel = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = "Export to CSV", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(foldersOnly);
        panel.Children.Add(buttons);
        var window = new Window
        {
            Title = AppInfo.Name,
            Content = panel,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Owner = owner,
        };
        ok.Click += (_, _) => window.DialogResult = true;
        return window.ShowDialog() == true ? foldersOnly.IsChecked == true : null;
    }
}
