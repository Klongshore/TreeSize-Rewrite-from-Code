using System.Windows;
using SpaceTree.Core;

namespace SpaceTree.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // --self-test: prove the published .exe starts and Core works, without showing a window. CI checks the exit code.
        if (e.Args.Contains("--self-test", StringComparer.OrdinalIgnoreCase))
        {
            Shutdown(RunSelfTest());
            return;
        }

        new MainWindow().Show();
    }

    private static int RunSelfTest()
    {
        try
        {
            SelfTest.Run();
            return 0;
        }
        catch (Exception)
        {
            return 1;
        }
    }
}
