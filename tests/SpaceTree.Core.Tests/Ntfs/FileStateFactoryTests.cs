using SpaceTree.Core.Ntfs;

namespace SpaceTree.Core.Tests.Ntfs;

/// <summary>Parsing the records <c>FSCTL_GET_NTFS_FILE_RECORD</c> returns, and mapping them to a <see cref="FileState"/>.</summary>
[TestClass]
public sealed class FileStateFactoryTests
{
    private static readonly DateTime Modified = new(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc);
    private const ulong Parent = (5UL << 48) | 5;

    private static ParsedRecord Parse(MftRecordBuilder builder, ulong recordNumber)
    {
        Assert.IsTrue(MftRecordParser.TryParse(builder.Build(), builder.UpdateSequenceStride, recordNumber, out var result));
        return result;
    }

    private static ulong Reference(ulong number, ushort sequence) => ((ulong)sequence << 48) | number;

    // --- Fixups already applied ---

    [TestMethod]
    public void given_a_record_still_holding_the_update_sequence_number_when_asked_then_it_needs_fixups()
    {
        var record = new MftRecordBuilder().AddFileName(Parent, "a.txt").Build();

        Assert.IsTrue(MftRecordParser.NeedsFixups(record, MftRecordParser.UpdateSequenceStride));
    }

    [TestMethod]
    public void given_a_record_whose_fixups_were_applied_when_asked_then_it_needs_none()
    {
        var record = new MftRecordBuilder().AddFileName(Parent, "a.txt").BuildWithFixupsApplied();

        Assert.IsFalse(MftRecordParser.NeedsFixups(record, MftRecordParser.UpdateSequenceStride));
    }

    [TestMethod]
    public void given_a_record_whose_fixups_were_applied_when_parsed_as_such_then_the_same_names_come_out()
    {
        var longName = string.Concat(Enumerable.Range(0, 250).Select(i => (char)('a' + (i % 26))));
        var builder = new MftRecordBuilder().AddStandardInformation(Modified, FileAttributes.Normal).AddFileName(Parent, longName);

        Assert.IsTrue(MftRecordParser.TryParse(builder.BuildWithFixupsApplied(), 512, 7, fixupsApplied: true, out var parsed));

        Assert.AreEqual(longName, parsed.Names.Single().Name);
    }

    [TestMethod]
    public void given_a_record_whose_fixups_were_applied_when_parsed_as_raw_then_it_is_rejected()
    {
        var record = new MftRecordBuilder().AddFileName(Parent, "a.txt").BuildWithFixupsApplied();

        Assert.IsFalse(MftRecordParser.TryParse(record, 512, 7, out _));
    }

    // --- Attribute list ---

    [TestMethod]
    public void given_a_resident_attribute_list_when_parsed_then_the_other_records_it_names_are_listed_once()
    {
        var own = Reference(42, 3);
        var builder = new MftRecordBuilder().AddAttributeList(own, Reference(900, 2), Reference(901, 2), Reference(900, 2));

        var parsed = Parse(builder, 42);

        CollectionAssert.AreEqual(new[] { Reference(900, 2), Reference(901, 2) }, parsed.ExtensionRecordReferences.ToArray());
        Assert.IsFalse(parsed.AttributeListIsNonResident);
    }

    [TestMethod]
    public void given_a_non_resident_attribute_list_when_parsed_then_it_is_flagged_unreadable()
    {
        var parsed = Parse(new MftRecordBuilder().AddNonResidentAttributeList(), 42);

        Assert.IsTrue(parsed.HasAttributeList && parsed.AttributeListIsNonResident);
        Assert.IsEmpty(parsed.ExtensionRecordReferences);
    }

    // --- FileState ---

    [TestMethod]
    public void given_a_file_record_when_mapped_then_names_sizes_and_date_come_from_it_and_dos_names_are_left_out()
    {
        var builder = new MftRecordBuilder().WithSequenceNumber(4)
            .AddStandardInformation(Modified, FileAttributes.Archive)
            .AddFileName(Parent, "Long File Name.txt")
            .AddFileName(Parent, "LONGFI~1.TXT", nameSpace: 2)
            .AddFileName(Reference(30, 1), "hard link.txt")
            .AddNonResidentData(allocatedSize: 8192, dataSize: 5000);
        var id = Reference(42, 4);

        var state = FileStateFactory.Create(id, Parse(builder, 42), []);

        Assert.IsTrue(state.Exists);
        Assert.AreEqual(id, state.FileId);
        CollectionAssert.AreEqual(new[] { (Parent, "Long File Name.txt"), (Reference(30, 1), "hard link.txt") }, state.Names.ToArray());
        Assert.AreEqual("8192|5000|None", $"{state.SizeOnDisk}|{state.LogicalSize}|{state.Flags}");
        Assert.AreEqual(Modified, state.LastModifiedUtc);
    }

    [TestMethod]
    public void given_a_small_resident_file_when_mapped_then_its_size_on_disk_is_its_length_rounded_up_to_8_bytes()
    {
        var builder = new MftRecordBuilder().WithSequenceNumber(1).AddStandardInformation(Modified, FileAttributes.Normal)
            .AddFileName(Parent, "tiny").AddResidentData(13);

        var state = FileStateFactory.Create(Reference(50, 1), Parse(builder, 50), []);

        Assert.AreEqual("16|13", $"{state.SizeOnDisk}|{state.LogicalSize}");
    }

    [TestMethod]
    public void given_compressed_sparse_and_cloud_attributes_when_mapped_then_flags_are_set()
    {
        var attributes = FileAttributes.Compressed | FileAttributes.SparseFile | FileAttributes.Offline;
        var builder = new MftRecordBuilder().WithSequenceNumber(1).AddStandardInformation(Modified, attributes)
            .AddFileName(Parent, "f").AddNonResidentData(100000, 100000, flags: 0x8001, totalAllocated: 4096);

        var state = FileStateFactory.Create(Reference(51, 1), Parse(builder, 51), []);

        Assert.AreEqual(ItemFlags.Compressed | ItemFlags.Sparse | ItemFlags.CloudOnly, state.Flags);
        Assert.AreEqual(4096L, state.SizeOnDisk);
    }

    [TestMethod]
    public void given_a_directory_when_mapped_then_it_is_a_folder_of_size_0()
    {
        var builder = new MftRecordBuilder().WithSequenceNumber(2).AsDirectory().AddStandardInformation(Modified, FileAttributes.Directory)
            .AddFileName(Parent, "Sub");

        var state = FileStateFactory.Create(Reference(60, 2), Parse(builder, 60), []);

        Assert.AreEqual("Folder|0|0", $"{state.Flags}|{state.SizeOnDisk}|{state.LogicalSize}");
    }

    [TestMethod]
    public void given_a_junction_when_mapped_then_it_is_a_folder_link_and_an_onedrive_tag_is_not_a_link()
    {
        var junction = new MftRecordBuilder().WithSequenceNumber(1).AsDirectory().AddFileName(Parent, "j").AddReparsePoint(0xA0000003);
        var oneDrive = new MftRecordBuilder().WithSequenceNumber(1).AsDirectory().AddFileName(Parent, "od").AddReparsePoint(0x9000701A);

        var junctionState = FileStateFactory.Create(Reference(61, 1), Parse(junction, 61), []);
        var oneDriveState = FileStateFactory.Create(Reference(62, 1), Parse(oneDrive, 62), []);

        Assert.AreEqual(ItemFlags.Folder | ItemFlags.Link, junctionState.Flags);
        Assert.AreEqual(ItemFlags.Folder, oneDriveState.Flags);
    }

    [TestMethod]
    public void given_extension_records_when_mapped_then_their_names_and_data_are_merged_in()
    {
        var baseBuilder = new MftRecordBuilder().WithSequenceNumber(6).AddStandardInformation(Modified, FileAttributes.Normal)
            .AddFileName(Parent, "main.bin").AddAttributeList(Reference(900, 1));
        var extension = new MftRecordBuilder().WithSequenceNumber(1).WithBaseRecord(Reference(70, 6))
            .AddFileName(Reference(31, 1), "second.bin").AddNonResidentData(allocatedSize: 1 << 20, dataSize: 1000000);
        var id = Reference(70, 6);

        var state = FileStateFactory.Create(id, Parse(baseBuilder, 70), [Parse(extension, 900)]);

        CollectionAssert.AreEqual(new[] { (Parent, "main.bin"), (Reference(31, 1), "second.bin") }, state.Names.ToArray());
        Assert.AreEqual("1048576|1000000", $"{state.SizeOnDisk}|{state.LogicalSize}");
    }

    [TestMethod]
    public void given_a_record_that_is_free_or_reused_or_an_extension_when_mapped_then_the_file_does_not_exist()
    {
        var free = Parse(new MftRecordBuilder().WithSequenceNumber(4).NotInUse().AddFileName(Parent, "x"), 42);
        var reused = Parse(new MftRecordBuilder().WithSequenceNumber(5).AddFileName(Parent, "x"), 42);
        var extension = Parse(new MftRecordBuilder().WithSequenceNumber(4).WithBaseRecord(Reference(9, 1)).AddFileName(Parent, "x"), 42);
        var id = Reference(42, 4);

        Assert.IsFalse(FileStateFactory.Create(id, free, []).Exists);
        Assert.IsFalse(FileStateFactory.Create(id, reused, []).Exists);
        Assert.IsFalse(FileStateFactory.Create(id, extension, []).Exists);
    }

    [TestMethod]
    public void given_a_record_number_other_than_asked_for_when_mapped_then_the_file_does_not_exist()
    {
        // FSCTL_GET_NTFS_FILE_RECORD returns the nearest in-use record at or below the one asked for.
        var lower = Parse(new MftRecordBuilder().WithSequenceNumber(4).AddFileName(Parent, "x"), 41);

        Assert.IsFalse(FileStateFactory.Create(Reference(42, 4), lower, []).Exists);
    }

    [TestMethod]
    public void given_metadata_records_when_asked_then_only_records_below_24_other_than_the_root_are_metadata()
    {
        Assert.IsTrue(FileStateFactory.IsMetadataFile(Reference(0, 1)));
        Assert.IsTrue(FileStateFactory.IsMetadataFile(Reference(11, 11)));
        Assert.IsTrue(FileStateFactory.IsMetadataFile(Reference(23, 1)));
        Assert.IsFalse(FileStateFactory.IsMetadataFile(Reference(5, 5)));
        Assert.IsFalse(FileStateFactory.IsMetadataFile(Reference(24, 1)));
    }
}
