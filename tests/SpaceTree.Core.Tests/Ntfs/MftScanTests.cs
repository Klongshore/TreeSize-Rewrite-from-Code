using SpaceTree.Core.Ntfs;
using static SpaceTree.Core.Tests.Ntfs.FakeNtfsVolumeBuilder;

namespace SpaceTree.Core.Tests.Ntfs;

[TestClass]
public sealed class MftScanTests
{
    private const string VolumeRoot = @"T:\";

    // --- Whole Volume ---

    [TestMethod]
    public void given_volume_root_as_scan_root_when_fast_scanned_then_record_5_is_the_scan_root_named_by_the_volume_path()
    {
        var records = Scan(new FakeNtfsVolumeBuilder().Build());

        var root = records.Single(r => r.ParentId == 0);
        Assert.AreEqual(VolumeRoot, root.Name);
        Assert.AreEqual(Ref(Root), root.Id);
        Assert.AreEqual(Ref(Root), root.FileId);
        Assert.AreEqual(ItemFlags.Folder, root.Flags);
    }

    [TestMethod]
    public void given_folders_and_files_when_fast_scanned_then_ids_and_parent_ids_are_file_references()
    {
        var volume = new FakeNtfsVolumeBuilder()
            .Folder(30, parent: Root, "docs")
            .File(31, parent: 30, "a.txt", size: 5000)
            .Build();

        var records = Scan(volume).ToDictionary(r => r.Name);

        Assert.AreEqual(new ItemRecord(Ref(30), Ref(Root), "docs", 0, 0, Modified, ItemFlags.Folder, Ref(30)), records["docs"]);
        Assert.AreEqual(new ItemRecord(Ref(31), Ref(30), "a.txt", 8192, 5000, Modified, ItemFlags.None, Ref(31)), records["a.txt"]);
    }

    [TestMethod]
    public void given_metadata_records_and_extend_contents_when_fast_scanned_then_they_are_left_out()
    {
        var volume = new FakeNtfsVolumeBuilder()
            .File(3, parent: Root, "$Volume")
            .Folder(24, parent: Extend, "$RmMetadata")
            .File(25, parent: 24, "$Repair")
            .File(26, parent: Root, "kept.txt")
            .Build();

        var names = Scan(volume).Select(r => r.Name).ToArray();

        CollectionAssert.AreEquivalent(new[] { VolumeRoot, "kept.txt" }, names);
    }

    [TestMethod]
    public void given_record_not_in_use_when_fast_scanned_then_it_is_left_out()
    {
        var volume = new FakeNtfsVolumeBuilder()
            .Record(30, new MftRecordBuilder().NotInUse().AddFileName(Ref(Root), "deleted.txt"))
            .Build();

        Assert.IsFalse(Scan(volume).Any(r => r.Name == "deleted.txt"));
    }

    [TestMethod]
    public void given_parent_reference_with_stale_sequence_number_when_fast_scanned_then_the_orphan_is_left_out()
    {
        var volume = new FakeNtfsVolumeBuilder()
            .Folder(30, parent: Root, "docs")
            .Record(31, new MftRecordBuilder().AddFileName((7UL << 48) | 30, "orphan.txt"))
            .Build();

        Assert.IsFalse(Scan(volume).Any(r => r.Name == "orphan.txt"));
    }

    [TestMethod]
    public void given_missing_standard_information_when_fast_scanned_then_last_modified_is_min_value()
    {
        var volume = new FakeNtfsVolumeBuilder()
            .Record(30, new MftRecordBuilder().AddFileName(Ref(Root), "bare.txt"))
            .Build();

        Assert.AreEqual(DateTime.MinValue, Scan(volume).Single(r => r.Name == "bare.txt").LastModifiedUtc);
    }

    // --- Hard links and extension records ---

    [TestMethod]
    public void given_file_with_two_names_when_fast_scanned_then_first_name_has_the_file_id_and_the_second_a_synthetic_id()
    {
        var volume = new FakeNtfsVolumeBuilder()
            .Folder(30, parent: Root, "a")
            .Folder(31, parent: Root, "b")
            .Record(32, new MftRecordBuilder()
                .AddStandardInformation(Modified, FileAttributes.Archive)
                .AddFileName(Ref(30), "data.bin")
                .AddFileName(Ref(31), "data-link.bin")
                .AddNonResidentData(allocatedSize: 4096, dataSize: 4000))
            .Build();

        var records = Scan(volume).ToDictionary(r => r.Name);

        var first = records["data.bin"];
        var second = records["data-link.bin"];
        Assert.AreEqual((Ref(32), Ref(30), Ref(32)), (first.Id, first.ParentId, first.FileId));
        Assert.AreEqual(0x8000_0000_0000_0000UL, second.Id & 0x8000_0000_0000_0000UL);
        Assert.AreEqual((Ref(31), Ref(32), 4096L, 4000L), (second.ParentId, second.FileId, second.SizeOnDisk, second.LogicalSize));
    }

    [TestMethod]
    public void given_many_hard_links_when_fast_scanned_then_every_synthetic_id_is_unique()
    {
        var builder = new FakeNtfsVolumeBuilder();
        for (ulong record = 30; record < 34; record++)
        {
            builder.Record(record, new MftRecordBuilder()
                .AddFileName(Ref(Root), $"{record}-1")
                .AddFileName(Ref(Root), $"{record}-2")
                .AddFileName(Ref(Root), $"{record}-3"));
        }

        var ids = Scan(builder.Build()).Select(r => r.Id).ToArray();

        Assert.HasCount(ids.Length, ids.Distinct().ToArray());
    }

    [TestMethod]
    public void given_extension_record_when_fast_scanned_then_its_names_and_data_join_the_base_record()
    {
        var volume = new FakeNtfsVolumeBuilder()
            .Folder(30, parent: Root, "other")
            .Record(31, new MftRecordBuilder()
                .AddStandardInformation(Modified, FileAttributes.Archive)
                .AddAttributeList()
                .AddFileName(Ref(Root), "big.bin"))
            .Record(40, new MftRecordBuilder()
                .WithBaseRecord(Ref(31))
                .AddFileName(Ref(30), "big-link.bin")
                .AddNonResidentData(allocatedSize: 1 << 20, dataSize: 1_000_000))
            .Build();

        var records = Scan(volume).Where(r => r.FileId == Ref(31)).ToDictionary(r => r.Name);

        CollectionAssert.AreEquivalent(new[] { "big.bin", "big-link.bin" }, records.Keys.ToArray());
        Assert.AreEqual((1L << 20, 1_000_000L), (records["big.bin"].SizeOnDisk, records["big.bin"].LogicalSize));
        Assert.AreEqual(Ref(30), records["big-link.bin"].ParentId);
        Assert.IsFalse(Scan(volume).Any(r => r.Id == Ref(40)));
    }

    [TestMethod]
    public void given_file_reference_with_bit_63_set_when_a_hard_link_gets_a_synthetic_id_then_ids_stay_unique()
    {
        // Record 30 with sequence number 0x8000 has file reference 0x8000_0000_0000_001E, the 30th synthetic Id.
        var builder = new FakeNtfsVolumeBuilder()
            .Record(30, new MftRecordBuilder().WithSequenceNumber(0x8000).AddFileName(Ref(Root), "reused.txt"));
        var linked = new MftRecordBuilder();
        for (var link = 0; link < 40; link++)
        {
            linked.AddFileName(Ref(Root), $"l{link}");
        }

        var volume = builder.Record(31, linked).WithGeometry(512, 4096, 4096).Build();

        var ids = Scan(volume).Select(r => r.Id).ToArray();

        Assert.HasCount(ids.Length, ids.Distinct().ToArray());
    }

    [TestMethod]
    public void given_folder_whose_name_is_in_an_extension_record_when_fast_scanned_then_its_children_are_emitted()
    {
        var volume = new FakeNtfsVolumeBuilder()
            .Record(30, new MftRecordBuilder().AsDirectory()
                .AddStandardInformation(Modified, FileAttributes.Directory)
                .AddAttributeList())
            .Record(40, new MftRecordBuilder().WithBaseRecord(Ref(30)).AddFileName(Ref(Root), "busy"))
            .File(31, parent: 30, "child.txt")
            .Build();

        var records = Scan(volume).ToDictionary(r => r.Name);

        Assert.AreEqual(Ref(30), records["child.txt"].ParentId);
        Assert.AreEqual(Ref(Root), records["busy"].ParentId);
    }

    // --- Flags ---

    [TestMethod]
    [DataRow(0xA0000003u, true)]
    [DataRow(0xA000000Cu, true)]
    [DataRow(0x9000001Au, false)]
    public void given_folder_with_reparse_tag_when_fast_scanned_then_junctions_and_symbolic_links_are_links_and_not_entered(uint tag, bool isLink)
    {
        var volume = new FakeNtfsVolumeBuilder()
            .Record(30, new MftRecordBuilder().AsDirectory()
                .AddStandardInformation(Modified, FileAttributes.Directory | FileAttributes.ReparsePoint)
                .AddFileName(Ref(Root), "reparse")
                .AddReparsePoint(tag))
            .File(31, parent: 30, "inside.txt")
            .Build();

        var records = Scan(volume).ToDictionary(r => r.Name);

        Assert.AreEqual(isLink ? ItemFlags.Folder | ItemFlags.Link : ItemFlags.Folder, records["reparse"].Flags);
        Assert.AreEqual(!isLink, records.ContainsKey("inside.txt"));
    }

    [TestMethod]
    public void given_file_symbolic_link_when_fast_scanned_then_it_is_a_link_of_size_zero()
    {
        var volume = new FakeNtfsVolumeBuilder()
            .Record(30, new MftRecordBuilder()
                .AddStandardInformation(Modified, FileAttributes.ReparsePoint)
                .AddFileName(Ref(Root), "link.txt")
                .AddReparsePoint(0xA000000C)
                .AddNonResidentData(allocatedSize: 4096, dataSize: 100))
            .Build();

        var link = Scan(volume).Single(r => r.Name == "link.txt");

        Assert.AreEqual((ItemFlags.Link, 0L, 0L), (link.Flags, link.SizeOnDisk, link.LogicalSize));
    }

    [TestMethod]
    [DataRow(FileAttributes.Compressed, ItemFlags.Compressed)]
    [DataRow(FileAttributes.SparseFile, ItemFlags.Sparse)]
    [DataRow(FileAttributes.Offline, ItemFlags.CloudOnly)]
    [DataRow((FileAttributes)0x400000, ItemFlags.CloudOnly)]
    [DataRow((FileAttributes)0x40000, ItemFlags.CloudOnly)]
    public void given_file_attributes_when_fast_scanned_then_flags_follow_the_walk_scan_rules(FileAttributes attributes, ItemFlags expected)
    {
        var volume = new FakeNtfsVolumeBuilder()
            .Record(30, new MftRecordBuilder()
                .AddStandardInformation(Modified, attributes)
                .AddFileName(Ref(Root), "file.bin"))
            .Build();

        Assert.AreEqual(expected, Scan(volume).Single(r => r.Name == "file.bin").Flags);
    }

    [TestMethod]
    public void given_compressed_file_when_fast_scanned_then_size_on_disk_is_total_allocated()
    {
        var volume = new FakeNtfsVolumeBuilder()
            .Record(30, new MftRecordBuilder()
                .AddStandardInformation(Modified, FileAttributes.Compressed)
                .AddFileName(Ref(Root), "c.bin")
                .AddNonResidentData(allocatedSize: 1 << 20, dataSize: 1 << 20, flags: 0x0001, totalAllocated: 8192))
            .Build();

        var file = Scan(volume).Single(r => r.Name == "c.bin");

        Assert.AreEqual((8192L, 1L << 20), (file.SizeOnDisk, file.LogicalSize));
    }

    [TestMethod]
    public void given_resident_file_when_fast_scanned_then_size_on_disk_is_its_length_rounded_up_to_8_bytes_as_windows_reports_it()
    {
        var volume = new FakeNtfsVolumeBuilder()
            .Record(30, new MftRecordBuilder()
                .AddStandardInformation(Modified, FileAttributes.Archive)
                .AddFileName(Ref(Root), "tiny.txt")
                .AddResidentData(100))
            .Build();

        var file = Scan(volume).Single(r => r.Name == "tiny.txt");

        Assert.AreEqual((104L, 100L), (file.SizeOnDisk, file.LogicalSize));
    }

    // --- Folder as Scan Root ---

    [TestMethod]
    public void given_folder_as_scan_root_when_fast_scanned_then_only_that_folder_and_its_descendants_are_emitted()
    {
        var volume = new FakeNtfsVolumeBuilder()
            .Folder(30, parent: Root, "Users")
            .Folder(31, parent: 30, "Ann")
            .File(32, parent: 31, "notes.txt")
            .Folder(33, parent: 31, "Pictures")
            .File(34, parent: 33, "cat.jpg")
            .File(35, parent: 30, "outside.txt")
            .File(36, parent: Root, "top.txt")
            .Build();

        var records = Scan(volume, @"T:\users\ANN\");

        var root = records.Single(r => r.ParentId == 0);
        Assert.AreEqual((@"T:\users\ANN", Ref(31), Ref(31)), (root.Name, root.Id, root.FileId));
        CollectionAssert.AreEquivalent(
            new[] { "notes.txt", "Pictures", "cat.jpg" },
            records.Where(r => r.ParentId != 0).Select(r => r.Name).ToArray());
    }

    [TestMethod]
    public void given_scan_root_folder_that_does_not_exist_when_fast_scanned_then_directory_not_found()
    {
        var volume = new FakeNtfsVolumeBuilder().Folder(30, parent: Root, "Users").Build();

        Assert.ThrowsExactly<DirectoryNotFoundException>(() => Scan(volume, @"T:\Users\Nobody"));
    }

    [TestMethod]
    public void given_scan_root_that_is_a_file_when_fast_scanned_then_directory_not_found()
    {
        var volume = new FakeNtfsVolumeBuilder().File(30, parent: Root, "file.txt").Build();

        Assert.ThrowsExactly<DirectoryNotFoundException>(() => Scan(volume, @"T:\file.txt"));
    }

    [TestMethod]
    public void given_scan_root_below_a_junction_when_fast_scanned_then_directory_not_found()
    {
        var volume = new FakeNtfsVolumeBuilder()
            .Record(30, new MftRecordBuilder().AsDirectory()
                .AddFileName(Ref(Root), "junction")
                .AddReparsePoint(0xA0000003))
            .Folder(31, parent: 30, "inside")
            .Build();

        Assert.ThrowsExactly<DirectoryNotFoundException>(() => Scan(volume, @"T:\junction"));
    }

    // --- Reading the MFT ---

    [TestMethod]
    public void given_mft_in_several_extents_when_fast_scanned_then_records_in_every_extent_are_found()
    {
        var volume = new FakeNtfsVolumeBuilder()
            .WithRecordCount(64)
            .WithMftExtentsAt(100, 20, 300, 40)
            .File(30, parent: Root, "second-extent.txt")
            .File(60, parent: Root, "last-extent.txt")
            .Build();

        var names = Scan(volume).Select(r => r.Name).ToArray();

        CollectionAssert.IsSubsetOf(new[] { "second-extent.txt", "last-extent.txt" }, names);
    }

    [TestMethod]
    public void given_fragmented_mft_with_later_runs_in_an_extension_record_when_fast_scanned_then_those_records_are_found()
    {
        var volume = new FakeNtfsVolumeBuilder()
            .WithRecordCount(64)
            .WithMftExtentsAt(100, 20, 300, 40)
            .WithMftRunsInExtensionRecord(15)
            .File(30, parent: Root, "second-extent.txt")
            .File(60, parent: Root, "last-extent.txt")
            .Build();

        var names = Scan(volume).Select(r => r.Name).ToArray();

        CollectionAssert.IsSubsetOf(new[] { "second-extent.txt", "last-extent.txt" }, names);
    }

    [TestMethod]
    public void given_corrupt_runs_in_an_mft_extension_record_when_fast_scanned_then_that_piece_is_skipped_and_the_rest_is_read()
    {
        var volume = new FakeNtfsVolumeBuilder()
            .WithRecordCount(64)
            .WithMftExtentsAt(100, 20, 300, 40)
            .WithMftRunsInExtensionRecord(15)
            .Record(16, new MftRecordBuilder()
                .WithBaseRecord(Ref(0))
                .AddNonResidentData(0, 0, startVcn: 8, dataRuns: [0x4F, 0x01]))
            .Folder(24, parent: Root, "first-extent")
            .Build();

        Assert.IsTrue(Scan(volume).Any(r => r.Name == "first-extent"));
    }

    [TestMethod]
    public void given_4096_byte_sectors_and_records_when_fast_scanned_then_records_parse_with_the_512_byte_stride()
    {
        var volume = new FakeNtfsVolumeBuilder()
            .WithGeometry(bytesPerSector: 4096, bytesPerCluster: 4096, recordSize: 4096)
            .WithRecordCount(32)
            .File(30, parent: Root, "on-4kn.txt")
            .Build();

        Assert.IsTrue(Scan(volume).Any(r => r.Name == "on-4kn.txt"));
    }

    [TestMethod]
    public void given_clusters_smaller_than_records_when_fast_scanned_then_records_spanning_several_clusters_are_read()
    {
        var volume = new FakeNtfsVolumeBuilder()
            .WithGeometry(bytesPerSector: 512, bytesPerCluster: 512, recordSize: 1024)
            .WithRecordCount(32)
            .WithMftExtentsAt(1000, 200, 3000, 400)
            .File(30, parent: Root, "far.txt")
            .Build();

        Assert.IsTrue(Scan(volume).Any(r => r.Name == "far.txt"));
    }

    [TestMethod]
    public void given_records_past_the_valid_data_length_when_fast_scanned_then_they_are_not_read()
    {
        var volume = new FakeNtfsVolumeBuilder()
            .WithRecordCount(64, validRecordCount: 40)
            .File(30, parent: Root, "valid.txt")
            .File(50, parent: Root, "beyond.txt")
            .Build();

        var names = Scan(volume).Select(r => r.Name).ToArray();

        CollectionAssert.Contains(names, "valid.txt");
        CollectionAssert.DoesNotContain(names, "beyond.txt");
    }

    // --- Outcome ---

    [TestMethod]
    public void given_journal_position_when_fast_scanned_then_the_outcome_is_a_completed_fast_scan_with_that_position()
    {
        var journal = new JournalPosition(0xABCD, 4242);

        var outcome = MftScan.Run(new FakeNtfsVolumeBuilder().Build(), journal, ScanRootAt(VolumeRoot), new RecordingSink(), CancellationToken.None);

        Assert.AreEqual(new ScanOutcome(ScanKind.Fast, true, journal), outcome);
    }

    [TestMethod]
    public void given_no_journal_when_fast_scanned_then_the_outcome_has_no_journal_position()
    {
        var outcome = MftScan.Run(new FakeNtfsVolumeBuilder().Build(), null, ScanRootAt(VolumeRoot), new RecordingSink(), CancellationToken.None);

        Assert.IsNull(outcome.Journal);
    }

    [TestMethod]
    public void given_cancelled_scan_when_fast_scanned_then_the_outcome_is_not_completed_and_nothing_is_emitted()
    {
        var sink = new RecordingSink();
        using var cts = new CancellationTokenSource();
        var volume = new FakeNtfsVolumeBuilder().Build();
        volume.OnRead = cts.Cancel;

        var outcome = MftScan.Run(volume, null, ScanRootAt(VolumeRoot), sink, cts.Token);

        Assert.IsFalse(outcome.Completed);
        Assert.IsEmpty(sink.Records);
    }

    [TestMethod]
    public void given_fast_scan_records_when_built_into_a_tree_then_hard_links_share_one_carrier()
    {
        var volume = new FakeNtfsVolumeBuilder()
            .Folder(30, parent: Root, "a")
            .Folder(31, parent: Root, "b")
            .Record(32, new MftRecordBuilder()
                .AddFileName(Ref(31), "z.bin")
                .AddFileName(Ref(30), "y.bin")
                .AddNonResidentData(allocatedSize: 4096, dataSize: 4096))
            .Build();
        var builder = new ItemTreeBuilder();
        foreach (var record in Scan(volume))
        {
            builder.Add(record);
        }

        var tree = builder.Build();

        Assert.AreEqual(4096L, tree.Root.SizeOnDisk);
    }

    private static ScanRoot ScanRootAt(string path) =>
        new(path, new VolumeInfo(VolumeRoot, "STTEST", "NTFS", VolumeKind.Fixed, 0, 0, ""));

    private static List<ItemRecord> Scan(INtfsVolume volume, string scanRootPath = VolumeRoot)
    {
        var sink = new RecordingSink();
        var outcome = MftScan.Run(volume, null, ScanRootAt(scanRootPath), sink, CancellationToken.None);
        Assert.IsTrue(outcome.Completed);
        return sink.Records;
    }

    private sealed class RecordingSink : IItemSink
    {
        private readonly Lock _lock = new();

        public List<ItemRecord> Records { get; } = [];

        public void Add(in ItemRecord record)
        {
            lock (_lock)
            {
                Records.Add(record);
            }
        }
    }
}
