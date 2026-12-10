using System.Windows;

namespace SpaceTree.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Windows10DarkTitleBar.Start(this);
    }
}
