using System.Windows;
using System.Windows.Controls;
using SpaceTree.Core;

namespace SpaceTree.App;

/// <summary>Recycle's confirmation and summary, as themed WPF windows (native message boxes don't follow dark mode).</summary>
internal sealed class UserPrompts(Window owner) : IUserPrompts
{
    private const int NamesShown = 10;

    public bool ConfirmRecycle(IReadOnlyList<string> paths, long totalSizeOnDisk)
    {
        var count = paths.Count == 1 ? "1 Item" : $"{paths.Count} Items";
        var names = string.Join("\n", paths.Take(NamesShown));
        if (paths.Count > NamesShown)
        {
            names += $"\nand {paths.Count - NamesShown} more";
        }

        return Show($"Move {count} ({SizeFormatter.Format(totalSizeOnDisk)}) to the Recycle Bin?\n\n{names}", "Recycle", "Cancel");
    }

    public void ShowRecycleSummary(string message) => Show(message, "OK", cancelText: null);

    /// <returns>True if the first button was chosen.</returns>
    private bool Show(string message, string okText, string? cancelText)
    {
        var ok = new Button { Content = okText, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(ok);
        Button? cancel = null;
        if (cancelText is not null)
        {
            // Cancel is the default, so Enter never recycles by accident.
            cancel = new Button { Content = cancelText, MinWidth = 80, IsCancel = true, IsDefault = true };
            buttons.Children.Add(cancel);
        }
        else
        {
            ok.IsDefault = true;
            ok.IsCancel = true;
        }

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 });
        panel.Children.Add(buttons);
        var window = new Window
        {
            Title = AppInfo.Name,
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            SizeToContent = SizeToContent.WidthAndHeight,
            MaxHeight = 600,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Owner = owner,
        };
        ok.Click += (_, _) => window.DialogResult = true;
        return window.ShowDialog() == true;
    }
}
