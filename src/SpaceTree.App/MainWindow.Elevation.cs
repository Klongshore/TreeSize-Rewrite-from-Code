using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using SpaceTree.Core;
using SpaceTree.Scanners;

namespace SpaceTree.App;

/// <summary>"Restart as administrator for fast scan": the banner above the tree and the elevated relaunch.</summary>
public partial class MainWindow
{
    /// <summary>The Win32 error a cancelled UAC prompt raises.</summary>
    private const int ErrorCancelled = 1223;

    private readonly ScanCoordinator _coordinator = new(AdminCheck.IsAdministrator(), new WalkScanner(), new FastScanner());

    /// <summary>The Scan Root shown in the tree, which an elevated relaunch scans again.</summary>
    private ScanRoot? _scanRoot;

    /// <summary>Picks the scanner for <paramref name="root"/> and shows the banner when elevating would give a Fast Scan.</summary>
    private IScanner ChooseScanner(ScanRoot root)
    {
        _scanRoot = root;
        ElevationBanner.Visibility = _coordinator.ShowElevationBanner(root.Volume) ? Visibility.Visible : Visibility.Collapsed;
        return _coordinator.ChooseScanner(root.Volume);
    }

    /// <summary>Relaunches elevated (UAC prompt) with the same Scan Root and closes; cancelling the prompt changes nothing.</summary>
    private void RestartAsAdministrator_Click(object sender, RoutedEventArgs e)
    {
        if (_scanRoot is null)
        {
            return;
        }

        try
        {
            using var _ = Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = ScanRootArgument.Format(_scanRoot.Path),
            });
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            // Elevation denied by policy, or the .exe moved: keep this window and its Scan.
            MessageBox.Show(this, $"Can't restart as administrator: {ex.Message}", AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Application.Current.Shutdown();
    }
}
