using SpaceTree.Core;

namespace SpaceTree.Scanners.Tests;

/// <summary>How the Walk Scan turns one listing entry that it doesn't enter into an <see cref="ItemRecord"/>.</summary>
[TestClass]
public sealed class WalkScannerRecordTests
{
    private const uint FolderAttribute = 0x10;
    private const uint ReparsePoint = 0x400;
    private const uint Compressed = 0x800;
    private const uint Sparse = 0x200;
    private const uint OneDriveTag = 0x9000001A;
    private const uint IoReparseTagMountPoint = 0xA0000003;
    private const uint IoReparseTagSymlink = 0xA000000C;

    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private static DirectoryEntry Entry(uint attributes, uint reparseTag = 0, long logicalSize = 70_000, long sizeOnDisk = 73_728) =>
        new("name", attributes, reparseTag, logicalSize, sizeOnDisk, Modified, FileId: 42);

    private static ItemRecord ToRecord(DirectoryEntry entry, long? compressedSize = 4096) =>
        WalkScanner.ToRecord(entry, id: 7, parentId: 3, @"C:\Data", _ => compressedSize);

    [TestMethod]
    public void given_plain_file_when_recorded_then_sizes_come_from_the_listing()
    {
        var record = ToRecord(Entry(0x20));

        Assert.AreEqual(new ItemRecord(7, 3, "name", 73_728, 70_000, Modified, ItemFlags.None, 42), record);
    }

    [TestMethod]
    [DataRow(IoReparseTagMountPoint, FolderAttribute, ItemFlags.Folder | ItemFlags.Link, DisplayName = "junction")]
    [DataRow(IoReparseTagSymlink, FolderAttribute, ItemFlags.Folder | ItemFlags.Link, DisplayName = "folder symbolic link")]
    [DataRow(IoReparseTagSymlink, 0u, ItemFlags.Link, DisplayName = "file symbolic link")]
    public void given_junction_or_symbolic_link_when_recorded_then_it_is_a_link_with_size_0(uint tag, uint directory, ItemFlags expected)
    {
        var record = ToRecord(Entry(ReparsePoint | directory, tag));

        Assert.AreEqual((expected, 0L, 0L), (record.Flags, record.SizeOnDisk, record.LogicalSize));
    }

    [TestMethod]
    public void given_other_reparse_tag_when_listed_then_it_is_not_a_link()
    {
        Assert.IsFalse(Entry(ReparsePoint | FolderAttribute, OneDriveTag).IsLink);
        Assert.IsFalse(Entry(FolderAttribute, IoReparseTagSymlink).IsLink, "the tag only counts with the reparse-point attribute");
        Assert.AreEqual(ItemFlags.None, ToRecord(Entry(ReparsePoint, OneDriveTag)).Flags);
    }

    [TestMethod]
    [DataRow(Compressed, ItemFlags.Compressed)]
    [DataRow(Sparse, ItemFlags.Sparse)]
    [DataRow(Compressed | Sparse, ItemFlags.Compressed | ItemFlags.Sparse)]
    public void given_compressed_or_sparse_file_when_recorded_then_size_on_disk_is_the_compressed_size(uint attributes, ItemFlags expected)
    {
        var record = ToRecord(Entry(attributes), compressedSize: 4096);

        Assert.AreEqual((expected, 4096L, 70_000L), (record.Flags, record.SizeOnDisk, record.LogicalSize));
    }

    [TestMethod]
    public void given_compressed_file_when_recorded_then_its_compressed_size_is_read_by_its_full_path()
    {
        string? path = null;

        WalkScanner.ToRecord(Entry(Compressed), 7, 3, @"C:\Data", p =>
        {
            path = p;
            return 4096;
        });

        Assert.AreEqual(@"C:\Data\name", path);
    }

    [TestMethod]
    public void given_compressed_size_unavailable_when_recorded_then_the_listing_size_is_kept()
    {
        var record = ToRecord(Entry(Compressed), compressedSize: null);

        Assert.AreEqual(73_728L, record.SizeOnDisk);
    }

    [TestMethod]
    [DataRow(0x400000u, DisplayName = "RECALL_ON_DATA_ACCESS")]
    [DataRow(0x40000u, DisplayName = "RECALL_ON_OPEN")]
    [DataRow(0x1000u, DisplayName = "OFFLINE")]
    public void given_cloud_only_file_when_recorded_then_it_is_marked_and_never_touched(uint attribute)
    {
        var touched = false;

        var record = WalkScanner.ToRecord(Entry(attribute | Sparse, sizeOnDisk: 0), 7, 3, @"C:\Data", _ =>
        {
            touched = true;
            return 0;
        });

        Assert.IsTrue(record.Flags.HasFlag(ItemFlags.CloudOnly));
        Assert.AreEqual((0L, 70_000L), (record.SizeOnDisk, record.LogicalSize));
        Assert.IsFalse(touched, "a cloud-only file must not be opened, not even for its compressed size");
    }
}
