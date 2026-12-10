using Moq;

namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class IndexStoreTests
{
    private const string Key = "NTFS-1A2B3C4D5E6F7788";

    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private string _folder = null!;
    private DateTimeOffset _now;
    private Mock<TimeProvider> _clock = null!;

    [TestInitialize]
    public void CreateFolder()
    {
        _folder = Path.Combine(Path.GetTempPath(), "SpaceTreeIndexTests", Guid.NewGuid().ToString("N"));
        _now = Start;
        _clock = new Mock<TimeProvider>();
        _clock.Setup(c => c.GetUtcNow()).Returns(() => _now);
    }

    [TestCleanup]
    public void DeleteFolder()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private IndexStore CreateStore() => new(_folder, _clock.Object);

    private string IndexPath(string key) => Path.Combine(_folder, key + ".stidx");

    private static ItemTree Build(IEnumerable<ItemRecord> records)
    {
        var builder = new ItemTreeBuilder();
        foreach (var record in records)
        {
            builder.Add(record);
        }

        return builder.Build();
    }

    /// <summary>Every field of every Item, depth-first in display order.</summary>
    private static List<string> Describe(ItemTree tree)
    {
        var lines = new List<string>();
        var stack = new Stack<Item>();
        stack.Push(tree.Root);
        while (stack.Count > 0)
        {
            var item = stack.Pop();
            lines.Add(string.Join('|',
                item.Id,
                item.Parent?.Id,
                item.FileId,
                item.FullPath,
                item.OwnSizeOnDisk,
                item.OwnLogicalSize,
                item.SizeOnDisk,
                item.LogicalSize,
                item.LastModifiedUtc.Ticks,
                item.LastModifiedUtc.Kind,
                item.Flags,
                item.Children?.Count));
            if (item.Children is { } children)
            {
                for (var i = children.Count - 1; i >= 0; i--)
                {
                    stack.Push(children[i]);
                }
            }
        }

        return lines;
    }

    private static readonly ItemRecord[] Sample =
    [
        new(1, 0, @"C:\", 0, 0, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), ItemFlags.Folder, 5),
        new(2, 1, "Users", 0, 0, new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc), ItemFlags.Folder, 0x0001_0000_0000_0042),
        new(3, 2, "naïve 日本.txt", 4096, 1234, new DateTime(2026, 3, 1, 1, 2, 3, DateTimeKind.Utc).AddTicks(7), ItemFlags.Compressed | ItemFlags.Sparse, ulong.MaxValue),
        new(4, 2, "Locked", 0, 0, new DateTime(2025, 12, 31, 0, 0, 0, DateTimeKind.Utc), ItemFlags.Folder | ItemFlags.Unreadable, 0),
        new(5, 1, "Junction", 0, 0, new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc), ItemFlags.Folder | ItemFlags.Link, 9),
        new(6, 1, "pagefile.sys", 8192, 8000, new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc), ItemFlags.CloudOnly, 10),
        new(7, 1, "empty.txt", 0, 0, DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc), ItemFlags.None, 0),
    ];

    private static IndexHeader Header(JournalPosition? journal) =>
        new(Key, @"C:\", ScanKind.Fast, new DateTime(2026, 5, 30, 8, 9, 10, DateTimeKind.Utc), journal, Sample.Length);

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void given_saved_index_when_loaded_then_every_item_and_total_matches(bool withJournal)
    {
        var original = Build(Sample);
        var store = CreateStore();
        store.Save(original, Header(withJournal ? new JournalPosition(0xDEAD_BEEF_0000_0001, 123_456_789_012) : null));

        Assert.IsTrue(store.TryLoad(Key, out var loaded, out _));

        CollectionAssert.AreEqual(Describe(original), Describe(loaded));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void given_saved_index_when_only_the_header_is_read_then_it_matches_and_the_index_is_not_marked_used(bool withJournal)
    {
        var header = Header(withJournal ? new JournalPosition(0xDEAD_BEEF_0000_0001, 123_456_789_012) : null);
        var store = CreateStore();
        store.Save(Build(Sample), header);
        File.SetLastWriteTimeUtc(IndexPath(Key), Start.UtcDateTime.AddDays(-3));
        _now = Start.AddDays(10);

        Assert.IsTrue(store.TryReadHeader(Key, out var read));

        Assert.AreEqual(header, read);
        Assert.AreEqual(Start.UtcDateTime.AddDays(-3), File.GetLastWriteTimeUtc(IndexPath(Key)));
    }

    [TestMethod]
    public void given_no_index_or_a_bad_one_when_only_the_header_is_read_then_it_fails_without_deleting_anything()
    {
        var store = CreateStore();
        Assert.IsFalse(store.TryReadHeader(Key, out _));

        File.WriteAllBytes(IndexPath(Key), [1, 2, 3]);

        Assert.IsFalse(store.TryReadHeader(Key, out _));
        Assert.IsTrue(File.Exists(IndexPath(Key)));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void given_saved_index_when_loaded_then_header_matches(bool withJournal)
    {
        var header = Header(withJournal ? new JournalPosition(0xDEAD_BEEF_0000_0001, 123_456_789_012) : null);
        var store = CreateStore();
        store.Save(Build(Sample), header);

        Assert.IsTrue(store.TryLoad(Key, out _, out var loadedHeader));

        Assert.AreEqual(header, loadedHeader);
    }

    [TestMethod]
    public void given_folder_missing_when_store_created_then_folder_exists()
    {
        _ = CreateStore();

        Assert.IsTrue(Directory.Exists(_folder));
    }

    [TestMethod]
    public void given_no_index_when_loaded_then_returns_false()
    {
        Assert.IsFalse(CreateStore().TryLoad(Key, out _, out _));
    }

    private void SaveSample(IndexStore store) => store.Save(Build(Sample), Header(new JournalPosition(1, 2)));

    private void CorruptAndAssertDeleted(Action<string> corrupt)
    {
        var store = CreateStore();
        SaveSample(store);
        corrupt(IndexPath(Key));

        var loaded = store.TryLoad(Key, out _, out _);

        Assert.IsFalse(loaded);
        Assert.IsFalse(File.Exists(IndexPath(Key)));
    }

    [TestMethod]
    public void given_index_with_bad_magic_when_loaded_then_file_is_deleted_and_returns_false()
    {
        CorruptAndAssertDeleted(path =>
        {
            var bytes = File.ReadAllBytes(path);
            bytes[0] = (byte)'X';
            File.WriteAllBytes(path, bytes);
        });
    }

    [TestMethod]
    public void given_index_with_unknown_version_when_loaded_then_file_is_deleted_and_returns_false()
    {
        CorruptAndAssertDeleted(path =>
        {
            var bytes = File.ReadAllBytes(path);
            BitConverter.TryWriteBytes(bytes.AsSpan(4, 4), 99);
            File.WriteAllBytes(path, bytes);
        });
    }

    [TestMethod]
    public void given_index_truncated_to_half_when_loaded_then_file_is_deleted_and_returns_false()
    {
        CorruptAndAssertDeleted(path =>
        {
            var bytes = File.ReadAllBytes(path);
            File.WriteAllBytes(path, bytes[..(bytes.Length / 2)]);
        });
    }

    [TestMethod]
    public void given_empty_index_file_when_loaded_then_file_is_deleted_and_returns_false()
    {
        CorruptAndAssertDeleted(path => File.WriteAllBytes(path, []));
    }

    [TestMethod]
    public void given_index_of_random_bytes_when_loaded_then_returns_false_without_throwing()
    {
        CorruptAndAssertDeleted(path =>
        {
            var bytes = File.ReadAllBytes(path);
            new Random(42).NextBytes(bytes.AsSpan(8));
            File.WriteAllBytes(path, bytes);
        });
    }

    [TestMethod]
    public void given_index_whose_item_has_missing_parent_when_loaded_then_file_is_deleted_and_returns_false()
    {
        CorruptAndAssertDeleted(path =>
        {
            using var writer = new BinaryWriter(File.Create(path));
            writer.Write("STIX"u8);
            writer.Write(2);
            writer.Write(Key);
            writer.Write(@"C:\");
            writer.Write((byte)ScanKind.Walk);
            writer.Write(0L);
            writer.Write(false);
            writer.Write(2L);
            WriteItem(writer, id: 1, parentId: 0, @"C:\", ItemFlags.Folder);
            WriteItem(writer, id: 2, parentId: 99, "orphan.txt", ItemFlags.None);
        });
    }

    [TestMethod]
    public void given_index_with_bytes_after_last_item_when_loaded_then_file_is_deleted_and_returns_false()
    {
        CorruptAndAssertDeleted(path => File.AppendAllText(path, "junk"));
    }

    private static void WriteItem(BinaryWriter writer, ulong id, ulong parentId, string name, ItemFlags flags)
    {
        writer.Write(id);
        writer.Write(parentId);
        writer.Write(0UL);
        writer.Write(name.Length);
        writer.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(name.AsSpan()));
        writer.Write(0L);
        writer.Write(0L);
        writer.Write(0L);
        writer.Write((int)flags);
    }

    [TestMethod]
    public void given_index_with_old_version_when_loaded_then_file_is_deleted_and_returns_false()
    {
        CorruptAndAssertDeleted(path =>
        {
            var bytes = File.ReadAllBytes(path);
            BitConverter.TryWriteBytes(bytes.AsSpan(4, 4), 1);
            File.WriteAllBytes(path, bytes);
        });
    }

    [TestMethod]
    public void given_names_with_unpaired_surrogates_when_saved_and_loaded_then_names_are_identical()
    {
        var odd = "bad\uD800name\uDC00.txt";
        var tree = Build(
        [
            new(1, 0, @"C:\", 0, 0, DateTime.UnixEpoch, ItemFlags.Folder, 1),
            new(2, 1, odd, 1, 1, DateTime.UnixEpoch, ItemFlags.None, 2),
            new(3, 1, new string('x', 5000), 1, 1, DateTime.UnixEpoch, ItemFlags.None, 3),
        ]);
        var store = CreateStore();
        store.Save(tree, Header(null));

        Assert.IsTrue(store.TryLoad(Key, out var loaded, out _));

        CollectionAssert.AreEquivalent(
            new[] { odd, new string('x', 5000) },
            loaded.Root.Children!.Select(c => c.Name).ToArray());
    }

    [TestMethod]
    public void given_index_copied_to_another_keys_name_when_loaded_then_returns_false()
    {
        var store = CreateStore();
        SaveSample(store);
        File.Copy(IndexPath(Key), IndexPath("NTFS-OTHER"));

        Assert.IsFalse(store.TryLoad("NTFS-OTHER", out _, out _));
    }

    [TestMethod]
    public void given_index_held_open_by_another_process_when_loaded_then_returns_false_and_file_is_kept()
    {
        var store = CreateStore();
        SaveSample(store);

        bool loaded;
        using (new FileStream(IndexPath(Key), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            loaded = store.TryLoad(Key, out _, out _);
        }

        Assert.IsFalse(loaded);
        Assert.IsTrue(File.Exists(IndexPath(Key)));
    }

    [TestMethod]
    public void given_folder_deleted_after_store_created_when_saved_and_cleaned_then_index_is_kept()
    {
        var store = CreateStore();
        Directory.Delete(_folder);

        SaveSample(store);
        store.DeleteOlderThan(TimeSpan.FromDays(90));

        Assert.AreEqual(Key, store.GetMostRecent());
    }

    [TestMethod]
    public void given_folder_deleted_after_store_created_when_cleaned_then_nothing_throws()
    {
        var store = CreateStore();
        Directory.Delete(_folder);

        store.DeleteOlderThan(TimeSpan.FromDays(90));

        Assert.IsNull(store.GetMostRecent());
    }

    private void SaveAs(IndexStore store, string key) =>
        store.Save(Build(Sample), Header(null) with { IndexKey = key });

    [TestMethod]
    public void given_index_saved_long_ago_when_loaded_then_last_write_time_is_now()
    {
        var store = CreateStore();
        SaveSample(store);
        _now = Start.AddDays(30);

        Assert.IsTrue(store.TryLoad(Key, out _, out _));

        Assert.AreEqual(_now.UtcDateTime, File.GetLastWriteTimeUtc(IndexPath(Key)));
    }

    [TestMethod]
    public void given_old_and_recent_indexes_when_older_than_90_days_deleted_then_only_recent_remain()
    {
        var store = CreateStore();
        SaveAs(store, "NTFS-OLD");
        _now = Start.AddDays(10);
        SaveAs(store, "NTFS-RECENT");
        _now = Start.AddDays(95);

        store.DeleteOlderThan(TimeSpan.FromDays(90));

        Assert.IsFalse(File.Exists(IndexPath("NTFS-OLD")));
        Assert.IsTrue(File.Exists(IndexPath("NTFS-RECENT")));
    }

    [TestMethod]
    public void given_old_and_recent_temp_leftovers_when_older_than_90_days_deleted_then_only_recent_remain()
    {
        var store = CreateStore();
        var oldTemp = IndexPath("NTFS-OLD") + ".tmp";
        var recentTemp = IndexPath("NTFS-RECENT") + ".tmp";
        File.WriteAllBytes(oldTemp, [1, 2, 3]);
        File.SetLastWriteTimeUtc(oldTemp, Start.UtcDateTime);
        File.WriteAllBytes(recentTemp, [1, 2, 3]);
        File.SetLastWriteTimeUtc(recentTemp, Start.AddDays(10).UtcDateTime);
        _now = Start.AddDays(95);

        store.DeleteOlderThan(TimeSpan.FromDays(90));

        Assert.IsFalse(File.Exists(oldTemp));
        Assert.IsTrue(File.Exists(recentTemp));
    }

    [TestMethod]
    public void given_old_index_loaded_recently_when_older_than_90_days_deleted_then_it_is_kept()
    {
        var store = CreateStore();
        SaveSample(store);
        _now = Start.AddDays(80);
        Assert.IsTrue(store.TryLoad(Key, out _, out _));
        _now = Start.AddDays(120);

        store.DeleteOlderThan(TimeSpan.FromDays(90));

        Assert.IsTrue(File.Exists(IndexPath(Key)));
    }

    [TestMethod]
    public void given_other_files_in_folder_when_older_than_90_days_deleted_then_they_are_kept()
    {
        var store = CreateStore();
        var other = Path.Combine(_folder, "notes.txt");
        File.WriteAllText(other, "keep me");
        File.SetLastWriteTimeUtc(other, Start.UtcDateTime);
        _now = Start.AddDays(365);

        store.DeleteOlderThan(TimeSpan.FromDays(90));

        Assert.IsTrue(File.Exists(other));
    }

    [TestMethod]
    public void given_no_indexes_when_most_recent_asked_then_returns_null()
    {
        Assert.IsNull(CreateStore().GetMostRecent());
    }

    [TestMethod]
    public void given_two_indexes_when_most_recent_asked_then_returns_last_saved()
    {
        var store = CreateStore();
        SaveAs(store, "NTFS-B");
        _now = Start.AddMinutes(1);
        SaveAs(store, "NTFS-A");

        Assert.AreEqual("NTFS-A", store.GetMostRecent());
    }

    [TestMethod]
    public void given_two_indexes_when_older_one_loaded_then_it_is_most_recent()
    {
        var store = CreateStore();
        SaveAs(store, "NTFS-A");
        _now = Start.AddMinutes(1);
        SaveAs(store, "NTFS-B");
        _now = Start.AddMinutes(2);

        Assert.IsTrue(store.TryLoad("NTFS-A", out _, out _));

        Assert.AreEqual("NTFS-A", store.GetMostRecent());
    }

    [TestMethod]
    public void given_newer_temp_leftover_when_most_recent_asked_then_it_is_ignored()
    {
        var store = CreateStore();
        SaveAs(store, "NTFS-A");
        var temp = IndexPath("NTFS-B") + ".tmp";
        File.WriteAllBytes(temp, [1]);
        File.SetLastWriteTimeUtc(temp, Start.AddDays(1).UtcDateTime);

        Assert.AreEqual("NTFS-A", store.GetMostRecent());
    }

    [TestMethod]
    public void given_index_saved_twice_when_loaded_then_second_save_wins_and_no_temp_file_remains()
    {
        var store = CreateStore();
        SaveSample(store);
        var smaller = Build([new(1, 0, @"D:\", 0, 0, Start.UtcDateTime, ItemFlags.Folder, 0)]);
        store.Save(smaller, Header(null) with { ScanRootPath = @"D:\" });

        Assert.IsTrue(store.TryLoad(Key, out var tree, out _));
        Assert.AreEqual(@"D:\", tree.Root.Name);
        Assert.IsFalse(File.Exists(IndexPath(Key) + ".tmp"));
    }
}
