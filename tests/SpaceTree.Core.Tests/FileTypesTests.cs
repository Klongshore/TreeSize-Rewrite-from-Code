namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class FileTypesTests
{
    [TestMethod]
    [DataRow("a.MP4", "mp4")]
    [DataRow("a.tar.gz", "gz")]
    [DataRow(".gitignore", "gitignore")]
    [DataRow("README", "")]
    [DataRow("file.", "")]
    public void given_file_name_when_key_taken_then_it_is_the_lowercase_extension_without_dot(string name, string expected)
    {
        Assert.AreEqual(expected, FileTypes.KeyOf(name));
    }

    [TestMethod]
    [DataRow("", "(no extension)")]
    [DataRow("mp4", ".mp4")]
    public void given_key_when_displayed_then_no_extension_is_spelled_out(string key, string expected)
    {
        Assert.AreEqual(expected, FileTypes.Display(key));
    }
}
