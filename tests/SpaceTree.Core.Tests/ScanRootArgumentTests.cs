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
}
