namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class WindowsAppModeTests
{
    [TestMethod]
    public void given_AppsUseLightTheme_is_zero_when_read_then_app_mode_is_dark()
    {
        Assert.AreEqual(AppMode.Dark, WindowsAppMode.FromAppsUseLightTheme(0));
    }

    [TestMethod]
    public void given_AppsUseLightTheme_is_one_when_read_then_app_mode_is_light()
    {
        Assert.AreEqual(AppMode.Light, WindowsAppMode.FromAppsUseLightTheme(1));
    }

    [TestMethod]
    public void given_AppsUseLightTheme_is_missing_when_read_then_app_mode_is_light_like_windows_default()
    {
        Assert.AreEqual(AppMode.Light, WindowsAppMode.FromAppsUseLightTheme(null));
    }

    [TestMethod]
    [DataRow(19045)] // Windows 10 22H2
    [DataRow(19041)] // Windows 10 2004
    public void given_windows_10_build_when_checked_then_title_bar_needs_dark_mode_fix(int build)
    {
        Assert.IsTrue(WindowsAppMode.NeedsDarkTitleBarFix(build));
    }

    [TestMethod]
    [DataRow(22000)] // Windows 11 21H2
    [DataRow(26100)] // Windows 11 24H2
    public void given_windows_11_build_when_checked_then_fluent_theme_handles_title_bar(int build)
    {
        Assert.IsFalse(WindowsAppMode.NeedsDarkTitleBarFix(build));
    }
}
