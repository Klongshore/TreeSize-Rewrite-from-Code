using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using SpaceTree.Core;

namespace SpaceTree.App;

/// <summary>
/// The Fluent theme (<c>ThemeMode="System"</c>) switches window contents between light and dark, live,
/// on every Windows version, but only darkens the title bar on Windows 11. On Windows 10 this sets
/// DWMWA_USE_IMMERSIVE_DARK_MODE on every window, when it loads and whenever the app mode changes,
/// then makes Windows repaint the frame, since Windows 10 doesn't redraw the caption by itself. Best effort.
/// </summary>
internal static partial class Windows10DarkTitleBar
{
    private const string PersonalizeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    /// <summary>DWMWA_USE_IMMERSIVE_DARK_MODE from Windows 10 2004 (build 19041) on.</summary>
    private const int DwmwaUseImmersiveDarkMode = 20;

    /// <summary>The undocumented value the same attribute had on Windows 10 1809–1909.</summary>
    private const int DwmwaUseImmersiveDarkModeBefore19041 = 19;

    private const uint SwpNoSize = 0x0001, SwpNoMove = 0x0002, SwpNoZOrder = 0x0004, SwpNoActivate = 0x0010, SwpFrameChanged = 0x0020;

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

        // SystemEvents normally raises this on the subscribing (UI) thread; the dispatcher makes sure,
        // and the app may be shutting down by the time it runs.
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (Application.Current is not { } current)
            {
                return;
            }

            foreach (Window window in current.Windows)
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
        if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int)) != 0)
        {
            _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeBefore19041, ref useDark, sizeof(int));
        }

        _ = SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
}
