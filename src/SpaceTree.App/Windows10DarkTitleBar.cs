using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using SpaceTree.Core;

namespace SpaceTree.App;

/// <summary>
/// The Fluent theme (<c>ThemeMode="System"</c>) switches window contents between light and dark, live,
/// on every Windows version, but only darkens the title bar on Windows 11. On Windows 10 this sets
/// DWMWA_USE_IMMERSIVE_DARK_MODE on every window, at load and whenever the app mode changes. Best effort:
/// older Windows 10 builds ignore the attribute.
/// </summary>
internal static partial class Windows10DarkTitleBar
{
    private const string PersonalizeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const int DwmwaUseImmersiveDarkMode = 20;

    /// <summary>Starts following the app mode on Windows 10; does nothing on Windows 11.</summary>
    public static void Start(Application app)
    {
        if (!WindowsAppMode.NeedsDarkTitleBarFix(Environment.OSVersion.Version.Build))
        {
            return;
        }

        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) => Apply((Window)sender)));

        // SystemEvents holds a static reference to the handler, so unsubscribe on exit.
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        app.Exit += (_, _) => SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }

    private static void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General)
        {
            return;
        }

        // Raised on a SystemEvents thread; windows belong to the UI thread.
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            foreach (Window window in Application.Current.Windows)
            {
                Apply(window);
            }
        });
    }

    private static void Apply(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var mode = WindowsAppMode.FromAppsUseLightTheme(Registry.GetValue(PersonalizeKey, "AppsUseLightTheme", null) as int?);
        var useDark = mode == AppMode.Dark ? 1 : 0;
        _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int));
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
