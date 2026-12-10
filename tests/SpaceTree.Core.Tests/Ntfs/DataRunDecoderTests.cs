using SpaceTree.Core.Ntfs;

namespace SpaceTree.Core.Tests.Ntfs;

[TestClass]
public sealed class DataRunDecoderTests
{
    [TestMethod]
    public void given_single_run_when_decoded_then_one_extent_at_its_lcn()
    {
        // Header 0x21: 1-byte length (0x18 = 24 clusters), 2-byte offset (0x5634 = LCN 22068).
        byte[] runs = [0x21, 0x18, 0x34, 0x56, 0x00];

        var decoded = DataRunDecoder.Decode(runs);

        CollectionAssert.AreEqual(new[] { new DataRun(0x5634, 24) }, decoded.ToArray());
    }

    [TestMethod]
    public void given_several_runs_with_negative_relative_offset_when_decoded_then_lcns_accumulate()
    {
        byte[] runs =
        [
            0x31, 0x10, 0x00, 0x00, 0x01,       // 16 clusters at LCN 0x010000 (65536)
            0x21, 0x08, 0x00, 0x10,             // 8 clusters at +0x1000 -> 69632
            0x21, 0x04, 0x00, 0xF0,             // 4 clusters at -0x1000 -> 65536
            0x11, 0x02, 0xFF,                   // 2 clusters at -1 -> 65535
            0x00,
        ];

        var decoded = DataRunDecoder.Decode(runs);

        CollectionAssert.AreEqual(
            new[] { new DataRun(65536, 16), new DataRun(69632, 8), new DataRun(65536, 4), new DataRun(65535, 2) },
            decoded.ToArray());
    }

    [TestMethod]
    public void given_sparse_run_between_runs_when_decoded_then_sparse_run_has_no_lcn_and_next_offset_is_relative_to_last_real_run()
    {
        byte[] runs =
        [
            0x11, 0x04, 0x20,                   // 4 clusters at LCN 32
            0x01, 0x10,                         // 16 sparse clusters
            0x11, 0x02, 0x08,                   // 2 clusters at 32 + 8 = 40
            0x00,
        ];

        var decoded = DataRunDecoder.Decode(runs);

        CollectionAssert.AreEqual(
            new[] { new DataRun(32, 4), new DataRun(null, 16), new DataRun(40, 2) },
            decoded.ToArray());
    }

    [TestMethod]
    public void given_terminator_before_trailing_bytes_when_decoded_then_bytes_after_terminator_are_ignored()
    {
        byte[] runs = [0x11, 0x01, 0x05, 0x00, 0x11, 0x09, 0x09];

        var decoded = DataRunDecoder.Decode(runs);

        CollectionAssert.AreEqual(new[] { new DataRun(5, 1) }, decoded.ToArray());
    }

    [TestMethod]
    public void given_only_terminator_when_decoded_then_no_runs()
    {
        byte[] runs = [0x00];

        var decoded = DataRunDecoder.Decode(runs);

        Assert.AreEqual(0, decoded.Count);
    }

    [TestMethod]
    [DataRow(new byte[] { 0x18, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00 }, DisplayName = "negative cluster count")]
    [DataRow(new byte[] { 0x11, 0x00, 0x05, 0x00 }, DisplayName = "zero cluster count")]
    [DataRow(new byte[] { 0x11, 0x01, 0xFF, 0x00 }, DisplayName = "offset before cluster 0")]
    [DataRow(new byte[] { 0x81, 0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x7F, 0x11, 0x01, 0x01, 0x00 }, DisplayName = "LCN overflow")]
    public void given_impossible_run_when_decoded_then_invalid_data(byte[] runs)
    {
        Assert.ThrowsExactly<InvalidDataException>(() => DataRunDecoder.Decode(runs));
    }

    [TestMethod]
    public void given_run_truncated_by_end_of_input_when_decoded_then_invalid_data()
    {
        byte[] runs = [0x31, 0x10, 0x00];

        Assert.ThrowsExactly<InvalidDataException>(() => DataRunDecoder.Decode(runs));
    }
}
