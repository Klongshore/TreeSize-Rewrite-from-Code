using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SpaceTree.Core.Tests;

/// <summary>Checks the files that shape the published .exe: the App manifest, the App project's publish settings and the release workflow.</summary>
[TestClass]
public sealed class PackagingTests
{
    private static readonly string AppFolder = Path.Combine(RepoRoot.Path, "src", "SpaceTree.App");

    [TestMethod]
    public void given_the_app_manifest_when_read_then_it_runs_as_invoker_long_path_aware_per_monitor_v2_on_windows_10()
    {
        var elements = XDocument.Load(Path.Combine(AppFolder, "app.manifest")).Descendants().ToList();
        string? Value(string localName) => elements.SingleOrDefault(e => e.Name.LocalName == localName)?.Value.Trim();

        var level = elements.Single(e => e.Name.LocalName == "requestedExecutionLevel");
        Assert.AreEqual("asInvoker", level.Attribute("level")?.Value);
        Assert.AreEqual("true", Value("longPathAware"));
        Assert.AreEqual("PerMonitorV2", Value("dpiAwareness"));
        Assert.IsTrue(
            elements.Any(e => e.Name.LocalName == "supportedOS" && e.Attribute("Id")?.Value == "{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}"),
            "Windows 10 must be listed as a supported OS.");
    }

    [TestMethod]
    public void given_the_app_project_when_read_then_it_embeds_the_manifest_and_publishes_one_self_contained_untrimmed_file()
    {
        var project = XDocument.Load(Path.Combine(AppFolder, "SpaceTree.App.csproj"));
        string? Property(string name) => project.Descendants(name).SingleOrDefault()?.Value;

        Assert.AreEqual("app.manifest", Property("ApplicationManifest"));
        Assert.AreEqual("$(AppName)", Property("AssemblyName"));
        Assert.AreEqual("win-x64;win-arm64", Property("RuntimeIdentifiers"));
        Assert.AreEqual("true", Property("PublishSingleFile"));
        Assert.AreEqual("true", Property("SelfContained"));
        Assert.AreEqual("true", Property("IncludeNativeLibrariesForSelfExtract"));
        Assert.AreEqual("false", Property("PublishTrimmed"));
        Assert.AreEqual("0.0.0-dev", Property("Version"));
    }

    [TestMethod]
    public void given_the_sources_when_searched_then_the_app_name_is_written_only_in_the_AppName_property()
    {
        string[] extensions = [".cs", ".xaml", ".csproj", ".props", ".manifest", ".yml", ".yaml"];
        var files = Directory.EnumerateFiles(Path.Combine(RepoRoot.Path, "src"), "*", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(RepoRoot.Path, ".github"), "*", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(RepoRoot.Path, "*.props"))
            .Where(path => extensions.Contains(Path.GetExtension(path)) && !IsBuildOutput(path));

        var hits = files
            .SelectMany(path => File.ReadLines(path).Select((line, i) => (path, line, number: i + 1)))
            .Where(x => StandaloneName.IsMatch(x.line))
            .Select(x => $"{Path.GetRelativePath(RepoRoot.Path, x.path)}: {x.line.Trim()}")
            .ToList();

        CollectionAssert.AreEqual(
            new[] { $"Directory.Build.props: <AppName>{AppInfo.Name}</AppName>" },
            hits,
            "The app name is written outside the AppName property:" + Environment.NewLine + string.Join(Environment.NewLine, hits));
    }

    [TestMethod]
    public void given_the_release_workflow_when_read_then_it_publishes_both_architectures_self_tests_x64_and_releases_only_on_tags()
    {
        var workflow = File.ReadAllText(Path.Combine(RepoRoot.Path, ".github", "workflows", "release.yml"));

        StringAssert.Contains(workflow, "tags: ['v*']");
        StringAssert.Contains(workflow, "workflow_dispatch:");
        StringAssert.Contains(workflow, "rid: [win-x64, win-arm64]");
        StringAssert.Contains(workflow, "--self-test");
        StringAssert.Contains(workflow, "if: startsWith(github.ref, 'refs/tags/v')");
    }

    /// <summary>
    /// The name as a word of its own, so also "SpaceTree.exe", but not as the first part of a project or namespace
    /// name such as SpaceTree.Core (a capitalised segment follows) or of the solution file.
    /// </summary>
    private static readonly Regex StandaloneName = new($@"(?<![\w.]){Regex.Escape(AppInfo.Name)}(?!\w|\.[A-Z]|\.slnx\b)");

    private static bool IsBuildOutput(string path) =>
        path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj");
}
