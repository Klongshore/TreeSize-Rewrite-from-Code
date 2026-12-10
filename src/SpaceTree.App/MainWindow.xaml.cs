using System.Windows;
using SpaceTree.Core;

namespace SpaceTree.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Title = AppInfo.Name;
    }
}
