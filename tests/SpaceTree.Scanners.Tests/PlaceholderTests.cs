using SpaceTree.Core;

namespace SpaceTree.Scanners.Tests;

/// <summary>Placeholder so the Windows CI job has a Scanners test to run until real scanner tests arrive.</summary>
[TestClass]
public sealed class PlaceholderTests
{
    [TestMethod]
    public void given_scanners_test_project_when_run_then_core_is_reachable()
    {
        Assert.AreEqual("SpaceTree", AppInfo.Name);
    }
}
