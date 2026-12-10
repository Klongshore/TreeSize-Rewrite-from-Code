using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SpaceTree.Core;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.App;

/// <summary>The Volume picker; its DataContext is a <see cref="VolumePickerViewModel"/>.</summary>
public partial class VolumePickerView : UserControl
{
    public VolumePickerView()
    {
        InitializeComponent();
    }

    private void ScanFolder_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not VolumePickerViewModel picker)
        {
            return;
        }

        var dialog = new OpenFolderDialog { Title = "Choose a folder to scan" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        try
        {
            picker.ScanFolder(dialog.FolderName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message, AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
