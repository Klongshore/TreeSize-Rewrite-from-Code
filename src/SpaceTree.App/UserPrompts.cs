using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using SpaceTree.Core;

namespace SpaceTree.App;

/// <summary>Recycle's confirmation and summary, as themed WPF windows (native message boxes don't follow dark mode).</summary>
internal sealed class UserPrompts(Window owner, Func<IDisposable> suspendLiveUpdates) : IUserPrompts
{
    private const int NamesShown = 10;

    public bool ConfirmRecycle(IReadOnlyList<string> paths, long totalSizeOnDisk)
    {
        var count = paths.Count == 1 ? "1 Item" : $"{paths.Count} Items";
        return Show($"Move {count} ({SizeFormatter.Format(totalSizeOnDisk)}) to the Recycle Bin?\n\n{NameList(paths)}", "Recycle", "Cancel");
    }

    public RecycleSummaryChoice ShowRecycleSummary(string message, int refusedCount)
    {
        if (refusedCount == 0)
        {
            Show(message, "OK", cancelText: null);
            return RecycleSummaryChoice.Close;
        }

        return Show(message, "Delete permanently…", "Close") ? RecycleSummaryChoice.DeleteRefusedPermanently : RecycleSummaryChoice.Close;
    }

    public bool ConfirmPermanentDelete(IReadOnlyList<string> paths, long totalSizeOnDisk)
    {
        var count = paths.Count == 1 ? "1 Item" : $"{paths.Count} Items";
        return Show(
            $"Permanently delete {count} ({SizeFormatter.Format(totalSizeOnDisk)})? This can't be undone.\n\n{NameList(paths)}",
            "Delete", "Cancel", "I understand this can't be undone");
    }

    public void ShowSummary(string message) => Show(message, "OK", cancelText: null);

    private static string NameList(IReadOnlyList<string> paths)
    {
        var names = string.Join("\n", paths.Take(NamesShown));
        return paths.Count > NamesShown ? $"{names}\nand {paths.Count - NamesShown} more" : names;
    }

    /// <param name="mustTick">When set, the first button stays disabled until the user ticks a box with this text.</param>
    /// <returns>True if the first button was chosen.</returns>
    private bool Show(string message, string okText, string? cancelText, string? mustTick = null)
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
        if (mustTick is not null)
        {
            var box = new CheckBox { Content = mustTick, Margin = new Thickness(0, 12, 0, 0) };
            ok.SetBinding(UIElement.IsEnabledProperty, new Binding(nameof(CheckBox.IsChecked)) { Source = box, Mode = BindingMode.OneWay });
            panel.Children.Add(box);
        }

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
        using (suspendLiveUpdates())
        {
            return window.ShowDialog() == true;
        }
    }
}
