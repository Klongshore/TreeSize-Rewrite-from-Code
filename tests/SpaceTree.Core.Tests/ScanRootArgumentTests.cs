namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class ScanRootArgumentTests
{
    [TestMethod]
    public void given_a_scan_root_argument_when_parsed_then_its_path_is_returned()
    {
        Assert.AreEqual(@"D:\Photos", ScanRootArgument.Parse(["--scan-root", @"D:\Photos"]));
    }

    [TestMethod]
    public void given_other_arguments_around_it_when_parsed_then_the_scan_root_is_still_found()
    {
        Assert.AreEqual(@"C:\", ScanRootArgument.Parse(["--verbose", "--SCAN-ROOT", @"C:\", "extra"]));
    }

    [TestMethod]
    public void given_no_scan_root_argument_when_parsed_then_null_is_returned()
    {
        Assert.IsNull(ScanRootArgument.Parse([]));
        Assert.IsNull(ScanRootArgument.Parse(["--other", "x"]));
    }

    [TestMethod]
    public void given_scan_root_without_a_path_when_parsed_then_null_is_returned()
    {
        Assert.IsNull(ScanRootArgument.Parse(["--scan-root"]));
        Assert.IsNull(ScanRootArgument.Parse(["--scan-root", "  "]));
    }

    [TestMethod]
    [DataRow(@"D:\Photos", @"--scan-root ""D:\Photos""")]
    [DataRow(@"D:\My Photos", @"--scan-root ""D:\My Photos""")]
    [DataRow(@"\\server\share\a b", @"--scan-root ""\\server\share\a b""")]
    public void given_a_path_when_formatted_then_it_is_quoted_after_the_argument_name(string path, string expected)
    {
        Assert.AreEqual(expected, ScanRootArgument.Format(path));
    }

    [TestMethod]
    [DataRow(@"C:\", @"--scan-root ""C:\\""")]
    [DataRow(@"D:\Photos\\", @"--scan-root ""D:\Photos\\\\""")]
    public void given_a_path_ending_in_a_backslash_when_formatted_then_the_backslashes_are_doubled_so_the_closing_quote_survives(string path, string expected)
    {
        // Windows reads \" as a literal quote, so "C:\" would arrive as C:" without the doubling.
        Assert.AreEqual(expected, ScanRootArgument.Format(path));
    }

    [TestMethod]
    public void given_a_path_containing_a_quote_when_formatted_then_the_quote_is_escaped()
    {
        Assert.AreEqual(@"--scan-root ""a\\\""b""", ScanRootArgument.Format(@"a\""b"));
    }
}
