using SpaceTree.Core.Ntfs;

namespace SpaceTree.Core.Tests.Ntfs;

[TestClass]
public sealed class MftRecordParserTests
{
    private static ParsedRecord Parse(MftRecordBuilder builder, ulong recordNumber = 42)
    {
        Assert.IsTrue(MftRecordParser.TryParse(builder.Build(), builder.BytesPerSector, recordNumber, out var result));
        return result;
    }

    [TestMethod]
    public void given_in_use_file_record_when_parsed_then_header_fields_are_read()
    {
        var parsed = Parse(new MftRecordBuilder().WithSequenceNumber(9), recordNumber: 1234);

        Assert.AreEqual(
            "1234|9|True|False|0",
            $"{parsed.RecordNumber}|{parsed.SequenceNumber}|{parsed.InUse}|{parsed.IsDirectory}|{parsed.BaseRecordReference}");
    }
}
