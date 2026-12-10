using SpaceTree.Core.Ntfs;

namespace SpaceTree.Core.Tests.Ntfs;

[TestClass]
public sealed class MftRecordParserTests
{
    private static ParsedRecord Parse(MftRecordBuilder builder, ulong recordNumber = 42)
    {
        Assert.IsTrue(MftRecordParser.TryParse(builder.Build(), builder.UpdateSequenceStride, recordNumber, out var result));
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

    // --- Fixups ---

    [TestMethod]
    public void given_name_crossing_sector_end_when_parsed_then_fixups_restore_original_bytes()
    {
        // $STANDARD_INFORMATION then a 250-character name: the name runs from 0xF2 to 0x2E6, across the
        // sector end at 0x1FE, which on disk holds the update sequence number instead of the name.
        var longName = string.Concat(Enumerable.Range(0, 250).Select(i => (char)('a' + (i % 26))));
        var builder = new MftRecordBuilder()
            .AddStandardInformation(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), FileAttributes.Normal)
            .AddFileName(5, longName);

        var parsed = Parse(builder);

        Assert.AreEqual(longName, parsed.Names.Single().Name);
    }

    [TestMethod]
    public void given_4096_byte_record_with_eight_512_byte_blocks_when_parsed_then_every_block_is_fixed_up()
    {
        var longName = new string('x', 255);
        var builder = new MftRecordBuilder()
            .WithSize(4096, 512)
            .AddStandardInformation(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), FileAttributes.Normal)
            .AddFileName(5, longName)
            .AddFileName(5, longName)
            .AddFileName(5, longName)
            .AddFileName(5, longName);

        var parsed = Parse(builder);

        Assert.IsTrue(parsed.Names.All(n => n.Name == longName));
    }

    [TestMethod]
    [DataRow(0x1FE, DisplayName = "end of first sector")]
    [DataRow(0x3FE, DisplayName = "end of last sector")]
    public void given_sector_end_not_matching_update_sequence_number_when_parsed_then_rejected(int sectorEnd)
    {
        var record = new MftRecordBuilder().AddFileName(5, "a.txt").Build();
        record[sectorEnd] ^= 0xFF;

        Assert.IsFalse(MftRecordParser.TryParse(record, 512, 42, out _));
    }

    [TestMethod]
    public void given_bad_signature_when_parsed_then_rejected()
    {
        var record = new MftRecordBuilder().Build();
        "BAAD"u8.CopyTo(record);

        Assert.IsFalse(MftRecordParser.TryParse(record, 512, 42, out _));
    }

    [TestMethod]
    public void given_sector_size_not_matching_update_sequence_count_when_parsed_then_rejected()
    {
        // A 1024-byte record has 2 fixup blocks of 512 bytes; reading it as one 1024-byte block must not silently
        // leave the first block's end unfixed.
        var record = new MftRecordBuilder().Build();

        Assert.IsFalse(MftRecordParser.TryParse(record, 1024, 42, out _));
    }

    [TestMethod]
    public void given_attribute_length_past_end_of_record_when_parsed_then_rejected()
    {
        var builder = new MftRecordBuilder().AddFileName(5, "a.txt");
        var record = builder.Build();
        int firstAttribute = BitConverter.ToUInt16(record, 0x14);
        BitConverter.GetBytes(4096u).CopyTo(record, firstAttribute + 4);

        Assert.IsFalse(MftRecordParser.TryParse(record, 512, 42, out _));
    }

    [TestMethod]
    [DataRow(1u)]
    [DataRow(8u)]
    [DataRow(15u)]
    public void given_attribute_shorter_than_its_header_when_parsed_then_rejected(uint length)
    {
        var record = new MftRecordBuilder().AddFileName(5, "a.txt").Build();
        int firstAttribute = BitConverter.ToUInt16(record, 0x14);
        BitConverter.GetBytes(length).CopyTo(record, firstAttribute + 4);

        Assert.IsFalse(MftRecordParser.TryParse(record, 512, 42, out _));
    }

    [TestMethod]
    public void given_record_zero_with_runs_offset_inside_attribute_header_when_parsed_then_rejected()
    {
        var record = new MftRecordBuilder().AddNonResidentData(allocatedSize: 4096, dataSize: 4096).Build();
        int firstAttribute = BitConverter.ToUInt16(record, 0x14);
        BitConverter.GetBytes((ushort)0x10).CopyTo(record, firstAttribute + 0x20);

        Assert.IsFalse(MftRecordParser.TryParse(record, 512, 0, out _));
    }

    [TestMethod]
    public void given_record_when_parsed_then_input_bytes_are_left_unchanged()
    {
        var record = new MftRecordBuilder().AddFileName(5, "a.txt").Build();
        var original = record.ToArray();

        MftRecordParser.TryParse(record, 512, 42, out _);

        CollectionAssert.AreEqual(original, record);
    }

    // --- Header flags ---

    [TestMethod]
    public void given_record_not_in_use_when_parsed_then_in_use_is_false()
    {
        var parsed = Parse(new MftRecordBuilder().NotInUse());

        Assert.IsFalse(parsed.InUse);
    }

    [TestMethod]
    public void given_directory_record_when_parsed_then_is_directory()
    {
        var parsed = Parse(new MftRecordBuilder().AsDirectory());

        Assert.IsTrue(parsed.IsDirectory);
    }

    [TestMethod]
    public void given_extension_record_when_parsed_then_base_record_reference_is_read()
    {
        const ulong baseReference = (3UL << 48) | 0x1234;

        var parsed = Parse(new MftRecordBuilder().WithBaseRecord(baseReference));

        Assert.AreEqual(baseReference, parsed.BaseRecordReference);
    }

    // --- $STANDARD_INFORMATION ---

    [TestMethod]
    public void given_standard_information_when_parsed_then_last_modified_and_attributes_are_read()
    {
        var modified = new DateTime(2025, 6, 7, 8, 9, 10, DateTimeKind.Utc);
        var builder = new MftRecordBuilder().AddStandardInformation(modified, FileAttributes.Hidden | FileAttributes.Archive);

        var parsed = Parse(builder);

        Assert.AreEqual($"{modified:O}|Hidden, Archive", $"{parsed.LastModifiedUtc:O}|{parsed.Attributes}");
    }

    [TestMethod]
    public void given_record_without_standard_information_when_parsed_then_last_modified_is_null()
    {
        var parsed = Parse(new MftRecordBuilder().WithBaseRecord(77).AddResidentData(10));

        Assert.IsNull(parsed.LastModifiedUtc);
    }

    // --- $FILE_NAME ---

    [TestMethod]
    public void given_win32_and_dos_names_when_parsed_then_dos_name_is_skipped()
    {
        var builder = new MftRecordBuilder()
            .AddFileName(5, "PROGRA~1", nameSpace: 2)
            .AddFileName(5, "Program Files", nameSpace: 1);

        var parsed = Parse(builder);

        CollectionAssert.AreEqual(new[] { "Program Files" }, parsed.Names.Select(n => n.Name).ToArray());
    }

    [TestMethod]
    public void given_hard_link_with_two_win32_names_when_parsed_then_both_come_back_with_their_parents()
    {
        const ulong photos = (1UL << 48) | 100;
        const ulong backup = (2UL << 48) | 200;
        var builder = new MftRecordBuilder()
            .AddFileName(photos, "beach.jpg")
            .AddFileName(backup, "beach-copy.jpg");

        var parsed = Parse(builder);

        CollectionAssert.AreEqual(
            new[] { (photos, "beach.jpg"), (backup, "beach-copy.jpg") },
            parsed.Names.ToArray());
    }

    [TestMethod]
    [DataRow((byte)0, DisplayName = "POSIX")]
    [DataRow((byte)3, DisplayName = "Win32 and DOS")]
    public void given_non_dos_namespace_when_parsed_then_name_is_kept(byte nameSpace)
    {
        var parsed = Parse(new MftRecordBuilder().AddFileName(5, "readme.md", nameSpace));

        Assert.AreEqual("readme.md", parsed.Names.Single().Name);
    }

    // --- $DATA ---

    [TestMethod]
    public void given_resident_data_when_parsed_then_logical_size_is_value_length_and_size_on_disk_is_zero()
    {
        var parsed = Parse(new MftRecordBuilder().AddResidentData(123));

        Assert.AreEqual("True|True|123|0", $"{parsed.HasData}|{parsed.IsResidentData}|{parsed.LogicalSize}|{parsed.SizeOnDisk}");
    }

    [TestMethod]
    public void given_non_resident_data_when_parsed_then_sizes_come_from_data_size_and_allocated_size()
    {
        var parsed = Parse(new MftRecordBuilder().AddNonResidentData(allocatedSize: 12288, dataSize: 10000));

        Assert.AreEqual("True|False|10000|12288", $"{parsed.HasData}|{parsed.IsResidentData}|{parsed.LogicalSize}|{parsed.SizeOnDisk}");
    }

    [TestMethod]
    public void given_compressed_non_resident_data_when_parsed_then_size_on_disk_is_total_allocated()
    {
        var builder = new MftRecordBuilder()
            .AddNonResidentData(allocatedSize: 65536, dataSize: 60000, flags: 0x0001, totalAllocated: 8192);

        var parsed = Parse(builder);

        Assert.AreEqual("60000|8192|True|False", $"{parsed.LogicalSize}|{parsed.SizeOnDisk}|{parsed.IsCompressed}|{parsed.IsSparse}");
    }

    [TestMethod]
    public void given_sparse_non_resident_data_when_parsed_then_size_on_disk_is_total_allocated()
    {
        var builder = new MftRecordBuilder()
            .AddNonResidentData(allocatedSize: 1_048_576, dataSize: 1_048_576, flags: 0x8000, totalAllocated: 4096);

        var parsed = Parse(builder);

        Assert.AreEqual("1048576|4096|False|True", $"{parsed.LogicalSize}|{parsed.SizeOnDisk}|{parsed.IsCompressed}|{parsed.IsSparse}");
    }

    [TestMethod]
    public void given_non_resident_data_with_non_zero_start_vcn_when_parsed_then_it_is_ignored()
    {
        var parsed = Parse(new MftRecordBuilder().WithBaseRecord(77).AddNonResidentData(allocatedSize: 4096, dataSize: 4096, startVcn: 16));

        Assert.AreEqual("False|0|0", $"{parsed.HasData}|{parsed.LogicalSize}|{parsed.SizeOnDisk}");
    }

    [TestMethod]
    public void given_only_named_data_stream_when_parsed_then_it_is_ignored()
    {
        var builder = new MftRecordBuilder()
            .AddResidentData(50, streamName: "Zone.Identifier")
            .AddNonResidentData(allocatedSize: 4096, dataSize: 4000, streamName: "big");

        var parsed = Parse(builder);

        Assert.AreEqual("False|0|0", $"{parsed.HasData}|{parsed.LogicalSize}|{parsed.SizeOnDisk}");
    }

    [TestMethod]
    public void given_named_stream_after_unnamed_data_when_parsed_then_sizes_come_from_unnamed_data()
    {
        var builder = new MftRecordBuilder()
            .AddResidentData(321)
            .AddResidentData(50, streamName: "Zone.Identifier");

        var parsed = Parse(builder);

        Assert.AreEqual("321|0", $"{parsed.LogicalSize}|{parsed.SizeOnDisk}");
    }

    [TestMethod]
    public void given_record_zero_when_parsed_then_data_runs_of_unnamed_data_are_returned()
    {
        byte[] runs = [0x31, 0x40, 0x00, 0x00, 0x0C, 0x21, 0x20, 0x00, 0x10, 0x00];
        var builder = new MftRecordBuilder().AddNonResidentData(allocatedSize: 393216, dataSize: 393216, dataRuns: runs);

        var parsed = Parse(builder, recordNumber: 0);

        CollectionAssert.AreEqual(
            new[] { new DataRun(0x0C0000, 0x40), new DataRun(0x0C1000, 0x20) },
            DataRunDecoder.Decode(parsed.DataRuns).ToArray());
    }

    [TestMethod]
    public void given_record_other_than_zero_when_parsed_then_no_data_runs_are_returned()
    {
        var parsed = Parse(new MftRecordBuilder().AddNonResidentData(allocatedSize: 4096, dataSize: 4096), recordNumber: 1);

        Assert.IsNull(parsed.DataRuns);
    }

    [TestMethod]
    public void given_record_zero_when_parsed_then_its_start_vcn_zero_piece_is_an_mft_data_piece()
    {
        byte[] runs = [0x11, 0x08, 0x10, 0x00];
        var parsed = Parse(new MftRecordBuilder().AddNonResidentData(allocatedSize: 8192, dataSize: 8192, dataRuns: runs), recordNumber: 0);

        Assert.HasCount(1, parsed.MftDataPieces);
        Assert.AreEqual(0L, parsed.MftDataPieces[0].StartVcn);
        CollectionAssert.AreEqual(new[] { new DataRun(0x10, 8) }, DataRunDecoder.Decode(parsed.MftDataPieces[0].Runs).ToArray());
    }

    [TestMethod]
    public void given_extension_record_of_record_zero_when_parsed_then_its_later_data_piece_is_an_mft_data_piece()
    {
        byte[] runs = [0x21, 0x10, 0x00, 0x20, 0x00];
        var builder = new MftRecordBuilder()
            .WithBaseRecord((1UL << 48) | 0)
            .AddNonResidentData(allocatedSize: 0, dataSize: 0, startVcn: 0x40, dataRuns: runs);

        var parsed = Parse(builder, recordNumber: 17);

        Assert.HasCount(1, parsed.MftDataPieces);
        Assert.AreEqual(0x40L, parsed.MftDataPieces[0].StartVcn);
        CollectionAssert.AreEqual(new[] { new DataRun(0x2000, 0x10) }, DataRunDecoder.Decode(parsed.MftDataPieces[0].Runs).ToArray());
        Assert.IsFalse(parsed.HasData);
    }

    [TestMethod]
    public void given_extension_record_of_another_file_when_parsed_then_it_has_no_mft_data_pieces()
    {
        var builder = new MftRecordBuilder()
            .WithBaseRecord((1UL << 48) | 99)
            .AddNonResidentData(allocatedSize: 0, dataSize: 0, startVcn: 0x40);

        Assert.IsEmpty(Parse(builder, recordNumber: 17).MftDataPieces);
    }

    // --- $REPARSE_POINT and $ATTRIBUTE_LIST ---

    [TestMethod]
    public void given_reparse_point_when_parsed_then_tag_is_read()
    {
        const uint mountPointTag = 0xA0000003;

        var parsed = Parse(new MftRecordBuilder().AsDirectory().AddReparsePoint(mountPointTag));

        Assert.AreEqual(mountPointTag, parsed.ReparseTag);
    }

    [TestMethod]
    public void given_attribute_list_when_parsed_then_has_attribute_list()
    {
        var parsed = Parse(new MftRecordBuilder().AddAttributeList());

        Assert.IsTrue(parsed.HasAttributeList);
    }

    [TestMethod]
    public void given_plain_file_record_when_parsed_then_no_reparse_tag_and_no_attribute_list()
    {
        var parsed = Parse(new MftRecordBuilder().AddFileName(5, "a.txt").AddResidentData(1));

        Assert.AreEqual("0|False", $"{parsed.ReparseTag}|{parsed.HasAttributeList}");
    }
}
