using SpaceTree.Core;

namespace SpaceTree.Scanners.Tests;

[TestClass]
[TestCategory("NtfsVolume")]
[DoNotParallelize]
public sealed class NtfsFixtureWalkScanTests
{
    private static string _fixturePath = "";

    [ClassInitialize]
    public static void BuildFixture(TestContext context) => _fixturePath = NtfsFixture.Build();

    [TestMethod]
    public async Task given_the_ntfs_fixture_when_walk_scanned_then_every_readable_layout_path_is_found_with_its_logical_size()
    {
        var (outcome, found) = await WalkScanAsync(_fixturePath);

        Assert.IsTrue(outcome.Completed);
        CollectionAssert.AreEquivalent(ExpectedReadableItems(), found);
    }

    [TestMethod]
    public async Task given_a_built_fixture_when_built_again_then_a_walk_scan_finds_the_same_layout()
    {
        var rebuiltPath = NtfsFixture.Build();

        var (outcome, found) = await WalkScanAsync(rebuiltPath);

        Assert.IsTrue(outcome.Completed);
        CollectionAssert.AreEquivalent(ExpectedReadableItems(), found);
    }

    /// <summary>"relative path|LogicalSize" for every fixture Item a Scan can reach (not those inside the denied folder).</summary>
    private static string[] ExpectedReadableItems() =>
        FixtureLayout.Items
            .Where(item => !FixtureLayout.IsInsideDeniedFolder(item))
            .Select(item => $"{item.RelativePath}|{item.LogicalSize}")
            .ToArray();

    /// <returns>The outcome and "relative path|LogicalSize" for every Item below the Scan Root.</returns>
    private static async Task<(ScanOutcome Outcome, string[] Found)> WalkScanAsync(string scanRootPath)
    {
        var sink = new RecordingSink();
        var volume = new VolumeInfo(Path.GetPathRoot(scanRootPath)!, "STTEST", "NTFS", VolumeKind.Fixed, 0, 0, "");

        var outcome = await new WalkScanner().ScanAsync(new ScanRoot(scanRootPath, volume), sink, progress: null, CancellationToken.None);

        var byId = sink.Records.ToDictionary(r => r.Id);
        var found = sink.Records
            .Where(r => r.ParentId != 0)
            .Select(r => $"{RelativePath(r, byId)}|{r.LogicalSize}")
            .ToArray();
        return (outcome, found);
    }

    private static string RelativePath(ItemRecord record, Dictionary<ulong, ItemRecord> byId)
    {
        var names = new List<string>();
        for (var r = record; r.ParentId != 0; r = byId[r.ParentId])
        {
            names.Add(r.Name);
        }

        names.Reverse();
        return string.Join('\\', names);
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
