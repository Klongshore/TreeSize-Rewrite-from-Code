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
            // The generated Main ignores Run()'s return value, so set the process exit code explicitly.
            Environment.ExitCode = RunSelfTest();
            Shutdown(Environment.ExitCode);
            return;
        }

        Windows10DarkTitleBar.Start(this);
        new MainWindow().Show();
    }

    /// <summary>Writes the tree to stdout, or the exception to stderr, for whoever redirected them (CI does).</summary>
    private static int RunSelfTest()
    {
        try
        {
            foreach (var line in SelfTest.Run())
            {
                Console.Out.WriteLine(line);
            }

            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
