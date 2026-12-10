namespace SpaceTree.Scanners.Tests;

[TestClass]
public sealed class FixtureLayoutTests
{
    [TestMethod]
    public void given_the_fixture_layout_when_read_then_its_long_path_is_longer_than_300_characters()
    {
        Assert.IsTrue(FixtureLayout.LongFile.Length > 300, $"{FixtureLayout.LongFile.Length} characters");
        Assert.IsTrue(FixtureLayout.LongFile.Split('\\').All(name => name.Length < 255), "every name fits NTFS's 255-character limit");
    }

    [TestMethod]
    public void given_the_fixture_layout_when_read_then_every_item_has_its_parent_folder_listed()
    {
        var paths = FixtureLayout.Items.Select(i => i.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var orphans = paths.Where(p => p.Contains('\\') && !paths.Contains(p[..p.LastIndexOf('\\')])).ToArray();

        Assert.AreEqual(0, orphans.Length, string.Join(", ", orphans));
    }
}
