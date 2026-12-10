using System.Globalization;

namespace SpaceTree.Core.Tests;

[TestClass]
[DoNotParallelize]
public sealed class SelfTestTests
{
    private CultureInfo _originalCulture = CultureInfo.CurrentCulture;

    [TestInitialize]
    public void UseInvariantCulture()
    {
        _originalCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
    }

    [TestCleanup]
    public void RestoreCulture() => CultureInfo.CurrentCulture = _originalCulture;

    [TestMethod]
    public void given_the_built_in_records_when_run_then_lists_every_item_largest_first_with_folder_totals()
    {
        var lines = SelfTest.Run();

        CollectionAssert.AreEqual(
            new[]
            {
                @"C:\SelfTest  3.00 MB",
                "  Videos  2.00 MB",
                "    big.mp4  2.00 MB",
                "  notes.txt  1.00 MB",
                "  empty.txt  0 bytes",
            },
            lines.ToArray());
    }
}
