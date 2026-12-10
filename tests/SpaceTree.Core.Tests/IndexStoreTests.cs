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
}
