using System.Globalization;

namespace SpaceTree.Core.Tests;

[TestClass]
[DoNotParallelize]
public sealed class SizeFormatterTests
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
    [DataRow(0L, "0 bytes")]
    [DataRow(1L, "1 bytes")]
    [DataRow(1023L, "1023 bytes")]
    [DataRow(1024L, "1.00 KB")]
    [DataRow(1536L, "1.50 KB")]
    [DataRow(10_240L, "10.0 KB")]
    [DataRow(102_400L, "100 KB")]
    [DataRow(10_235L, "10.0 KB")]
    [DataRow(102_350L, "100 KB")]
    [DataRow(1_048_575L, "1.00 MB")]
    [DataRow(1_048_576L, "1.00 MB")]
    [DataRow(1_320_702_444L, "1.23 GB")]
    [DataRow(13_207_024_435L, "12.3 GB")]
    [DataRow(132_070_244_352L, "123 GB")]
    [DataRow(1_099_511_627_776L, "1.00 TB")]
    [DataRow(1_125_899_906_842_624L, "1024 TB")]
    public void given_byte_counts_when_formatted_then_explorer_style_text(long bytes, string expected)
    {
        Assert.AreEqual(expected, SizeFormatter.Format(bytes));
    }

    [TestMethod]
    public void given_comma_decimal_culture_when_formatted_then_uses_comma()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

        Assert.AreEqual("1,50 KB", SizeFormatter.Format(1536));
    }
}
