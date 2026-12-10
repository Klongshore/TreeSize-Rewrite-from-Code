using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.App;

/// <summary>
/// Shows the right-click menu for the selection of any list of Items: the real Windows menu with the app's own items on top
/// when the selected Items share a parent folder, otherwise (or if that fails) a WPF menu with the same items.
/// </summary>
internal sealed class ItemContextMenu
{
    private readonly Action<IReadOnlyList<string>> _afterShellCommand;
    private readonly ContextMenu? _fallback;

    /// <param name="afterShellCommand">Called with the selected paths after a Windows menu command ran, to Refresh their parent folders.</param>
    /// <param name="fallback">The WPF menu to open instead of building one, already bound to the menu view model; the caller placed it.</param>
    public ItemContextMenu(Action<IReadOnlyList<string>> afterShellCommand, ContextMenu? fallback = null)
    {
        ArgumentNullException.ThrowIfNull(afterShellCommand);
        _afterShellCommand = afterShellCommand;
        _fallback = fallback;
    }

    /// <param name="owner">The list the menu belongs to.</param>
    /// <param name="screenPoint">Where to open the menu, in device pixels.</param>
    /// <param name="extended">True when Shift was held: the Windows menu shows its extended verbs.</param>
    public void Show(FrameworkElement owner, ItemMenuViewModel menu, Point screenPoint, bool extended)
    {
        var paths = menu.TargetItems().Select(i => i.FullPath).ToList();
        if (ShellMenuPolicy.SharedParent(paths) is not null && PresentationSource.FromVisual(owner) is HwndSource window)
        {
            ShellMenuOutcome outcome;
            try
            {
                outcome = ShellContextMenu.Show(
                    window, paths, (int)screenPoint.X, (int)screenPoint.Y, extended,
                    menu.RecycleCommand.CanExecute(null), menu.PermanentDeleteCommand.CanExecute(null), menu.ShowRefresh, menu.ShowInTreeCommand.CanExecute(null),
                    menu.ExportFolderVisible ? menu.ExportFolderAvailable : null);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                outcome = ShellMenuOutcome.Unavailable;
            }

            if (outcome != ShellMenuOutcome.Unavailable)
            {
                Run(outcome, menu, paths);
                return;
            }
        }

        ShowWpfMenu(owner, menu, screenPoint);
    }

    private void Run(ShellMenuOutcome outcome, ItemMenuViewModel menu, IReadOnlyList<string> paths)
    {
        switch (outcome)
        {
            case ShellMenuOutcome.ShowInTree:
                menu.ShowInTreeCommand.Execute(null);
                break;
            case ShellMenuOutcome.Refresh:
                menu.RefreshCommand.Execute(null);
                break;
            case ShellMenuOutcome.CopyPath:
                menu.CopyPathCommand.Execute(null);
                break;
            case ShellMenuOutcome.ExportFolder:
                menu.ExportFolderCommand.Execute(null);
                break;
            case ShellMenuOutcome.Recycle:
                menu.RecycleCommand.Execute(null);
                break;
            case ShellMenuOutcome.PermanentDelete:
                menu.PermanentDeleteCommand.Execute(null);
                break;
            case ShellMenuOutcome.ShellCommandRan:
                _afterShellCommand(paths);
                break;
        }
    }

    private void ShowWpfMenu(FrameworkElement owner, ItemMenuViewModel menu, Point screenPoint)
    {
        var wpfMenu = _fallback;
        if (wpfMenu is null)
        {
            wpfMenu = Build(menu);
            var toDip = PresentationSource.FromVisual(owner)?.CompositionTarget?.TransformFromDevice;
            var point = toDip?.Transform(screenPoint) ?? screenPoint;
            wpfMenu.PlacementTarget = owner;
            wpfMenu.Placement = PlacementMode.AbsolutePoint;
            wpfMenu.HorizontalOffset = point.X;
            wpfMenu.VerticalOffset = point.Y;
        }

        wpfMenu.IsOpen = true;
    }

    private static ContextMenu Build(ItemMenuViewModel menu)
    {
        var result = new ContextMenu { DataContext = menu };
        if (menu.ShowInTreeVisible)
        {
            result.Items.Add(new MenuItem { Header = "Show in _tree", Command = menu.ShowInTreeCommand });
        }

        if (menu.ShowRefresh)
        {
            result.Items.Add(new MenuItem { Header = "_Refresh", Command = menu.RefreshCommand });
        }

        result.Items.Add(new MenuItem { Header = "Copy _path", Command = menu.CopyPathCommand });
        if (menu.ExportFolderVisible)
        {
            result.Items.Add(new MenuItem { Header = "_Export this folder…", Command = menu.ExportFolderCommand });
        }

        result.Items.Add(new Separator());
        result.Items.Add(new MenuItem { Header = "Re_cycle…", Command = menu.RecycleCommand });
        result.Items.Add(new MenuItem { Header = "Delete _permanently…", Command = menu.PermanentDeleteCommand });
        return result;
    }
}
