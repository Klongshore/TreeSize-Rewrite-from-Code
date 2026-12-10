namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class AppInfoTests
{
    [TestMethod]
    public void given_the_build_when_name_is_read_then_it_comes_from_the_AppName_msbuild_property()
    {
        var props = File.ReadAllText(Path.Combine(RepoRoot.Path, "Directory.Build.props"));

        StringAssert.Contains(props, $"<AppName>{AppInfo.Name}</AppName>");
    }

    [TestMethod]
    [DataRow("0.1.0", "0.1.0")]
    [DataRow("0.1.0+3f3c8f5a", "0.1.0")]
    [DataRow("0.0.0-dev+3f3c8f5a", "0.0.0-dev")]
    [DataRow(null, "unknown")]
    [DataRow("", "unknown")]
    public void given_an_informational_version_when_displayed_then_build_metadata_is_dropped(string? informational, string expected)
    {
        Assert.AreEqual(expected, AppInfo.DisplayVersion(informational));
    }

    [TestMethod]
    public void given_version_and_runtime_when_about_text_is_built_then_it_lists_name_version_and_runtime()
    {
        var text = AppInfo.AboutText("0.1.0+3f3c8f5a", ".NET 10.0.1");

        Assert.AreEqual($"{AppInfo.Name}{Environment.NewLine}Version 0.1.0{Environment.NewLine}.NET 10.0.1", text);
    }
}
