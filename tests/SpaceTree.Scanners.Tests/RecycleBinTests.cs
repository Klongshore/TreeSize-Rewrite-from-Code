namespace SpaceTree.Scanners.Tests;

[TestClass]
public class RecycleBinTests
{
    [TestMethod]
    public void given_a_volume_not_labelled_STTEST_when_emptying_then_it_throws_without_touching_it()
    {
        var notTheTestVolume = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows))!;

        Assert.ThrowsExactly<InvalidOperationException>(() => RecycleBin.Empty(notTheTestVolume));
    }

    [TestMethod]
    public void given_a_path_on_no_volume_when_emptying_then_it_throws()
    {
        Assert.ThrowsExactly<InvalidOperationException>(() => RecycleBin.Empty(@"\\no-such-server\share\"));
    }
}
