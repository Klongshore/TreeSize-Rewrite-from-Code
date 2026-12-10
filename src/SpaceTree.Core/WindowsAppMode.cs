namespace SpaceTree.Core;

/// <summary>The Windows light/dark "app mode" the App follows.</summary>
public enum AppMode
{
    Light,
    Dark,
}

/// <summary>
/// Plain decisions about the Windows app mode. The App reads the registry and the OS build and
/// applies the result; the logic lives here so it is tested on any OS.
/// </summary>
public static class WindowsAppMode
{
    /// <summary>The first Windows 11 build. From here on the WPF Fluent theme darkens the title bar itself.</summary>
    public const int FirstWindows11Build = 22000;

    /// <summary>
    /// Maps the <c>AppsUseLightTheme</c> DWORD (HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize)
    /// to an <see cref="AppMode"/>: 0 is dark; anything else, or a missing value, is light, as in Windows.
    /// </summary>
    public static AppMode FromAppsUseLightTheme(int? value) => value == 0 ? AppMode.Dark : AppMode.Light;

    /// <summary>
    /// Whether the App must darken window title bars itself: the WPF Fluent theme only does it on Windows 11,
    /// so on Windows 10 the App sets DWMWA_USE_IMMERSIVE_DARK_MODE (best effort).
    /// </summary>
    public static bool NeedsDarkTitleBarFix(int windowsBuild) => windowsBuild < FirstWindows11Build;
}
