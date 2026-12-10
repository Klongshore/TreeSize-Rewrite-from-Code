using System.Diagnostics;
using System.Globalization;
using SpaceTree.Core;

namespace SpaceTree.Scanners.Tests;

/// <summary>Fast Scan against the NTFS fixture: it must give the same tree as a Walk Scan. Needs administrator rights.</summary>
[TestClass]
[TestCategory("NtfsVolume")]
[DoNotParallelize]
public sealed class NtfsFixtureFastScanTests
{
    private static string _fixturePath = "";

    [ClassInitialize]
    public static void BuildFixture(TestContext context) => _fixturePath = NtfsFixture.Build();

    [TestMethod]
    public async Task given_the_ntfs_fixture_when_walk_and_fast_scanned_then_both_give_the_same_normalised_items()
    {
        var walk = Normalise(await ScanAsync(new WalkScanner(), _fixturePath));
        var fast = Normalise(await ScanAsync(new FastScanner(), _fixturePath));

        var onlyWalk = walk.Except(fast).Order(StringComparer.Ordinal).ToList();
        var onlyFast = fast.Except(walk).Order(StringComparer.Ordinal).ToList();
        Assert.IsTrue(
            onlyWalk.Count == 0 && onlyFast.Count == 0,
            "Walk Scan and Fast Scan differ (relative path | flags | LogicalSize | SizeOnDisk | LastModifiedUtc | hard-link carrier):\n"
            + string.Concat(onlyWalk.Select(line => $"  walk only: {line}\n"))
            + string.Concat(onlyFast.Select(line => $"  fast only: {line}\n")));
        Assert.HasCount(FixtureLayout.Items.Count(item => !IsDenied(item.RelativePath)), fast);
    }

    [TestMethod]
    public async Task given_a_folder_denying_list_when_walk_and_fast_scanned_then_walk_marks_it_unreadable_and_fast_sees_inside()
    {
        var walk = await ScanAsync(new WalkScanner(), _fixturePath);
        var fast = await ScanAsync(new FastScanner(), _fixturePath);

        Assert.IsTrue(Find(walk, FixtureLayout.DeniedFolder).Flags.HasFlag(ItemFlags.Unreadable));
        var fastDenied = Find(fast, FixtureLayout.DeniedFolder);
        Assert.IsFalse(fastDenied.Flags.HasFlag(ItemFlags.Unreadable));
        Assert.AreEqual(FixtureLayout.DeniedFileSize, Find(fast, FixtureLayout.DeniedFile).LogicalSize);
    }

    [TestMethod]
    public async Task given_a_scan_root_through_a_junction_when_fast_scanned_then_it_falls_back_to_a_walk_scan()
    {
        var sink = new RecordingSink();

        var outcome = await new FastScanner().ScanAsync(
            Root(Path.Combine(_fixturePath, FixtureLayout.Junction)), sink, progress: null, CancellationToken.None);

        Assert.AreEqual(ScanKind.Walk, outcome.Kind);
        Assert.IsTrue(sink.Records.Any(r => r.Name == "4096.bin"));
    }

    [TestMethod]
    public async Task given_a_folder_as_scan_root_when_fast_scanned_then_only_that_folder_and_its_descendants_are_emitted()
    {
        var linksFolder = Path.Combine(_fixturePath, "links");

        var tree = await ScanAsync(new FastScanner(), linksFolder);

        Assert.AreEqual(linksFolder, tree.Root.FullPath);
        CollectionAssert.AreEquivalent(
            new[] { "a", @"a\data.bin", "b", @"b\data-link.bin" },
            Descendants(tree.Root).Select(item => RelativePath(tree.Root, item)).ToArray());
    }

    [TestMethod]
    public async Task given_a_volume_with_a_change_journal_when_fast_scanned_then_the_journal_position_is_returned()
    {
        var volumeRoot = NtfsFixture.VolumeRoot();
        Run("fsutil.exe", $"usn createjournal m=33554432 a=4194304 {volumeRoot.TrimEnd('\\')}");
        var expectedJournalId = QueryJournalId(volumeRoot);
        File.WriteAllText(Path.Combine(volumeRoot, "journal-change.txt"), "a change, so the journal's next USN is past 0");

        var outcome = await new FastScanner().ScanAsync(Root(_fixturePath), new NullSink(), progress: null, CancellationToken.None);

        Assert.AreEqual(ScanKind.Fast, outcome.Kind);
        Assert.IsTrue(outcome.Completed);
        Assert.IsNotNull(outcome.Journal);
        Assert.AreEqual(expectedJournalId, outcome.Journal.JournalId);
        Assert.IsGreaterThan(0L, outcome.Journal.NextUsn);
    }

    private static bool IsDenied(string relativePath) =>
        relativePath.Equals(FixtureLayout.DeniedFolder, StringComparison.OrdinalIgnoreCase)
        || relativePath.StartsWith(FixtureLayout.DeniedFolder + @"\", StringComparison.OrdinalIgnoreCase);

    /// <summary>One line per Item below the Scan Root, except the denied folder and its contents.</summary>
    private static HashSet<string> Normalise(ItemTree tree) =>
        Descendants(tree.Root)
            .Select(item => (Path: RelativePath(tree.Root, item), Item: item))
            .Where(entry => !IsDenied(entry.Path))
            .Select(entry => string.Join(
                " | ",
                entry.Path,
                entry.Item.Flags,
                entry.Item.OwnLogicalSize.ToString(CultureInfo.InvariantCulture),
                entry.Item.OwnSizeOnDisk.ToString(CultureInfo.InvariantCulture),
                entry.Item.LastModifiedUtc.ToString("O", CultureInfo.InvariantCulture),
                entry.Item.HardLinkCarrier is { } carrier ? RelativePath(tree.Root, carrier) : "-"))
            .ToHashSet(StringComparer.Ordinal);

    private static Item Find(ItemTree tree, string relativePath) =>
        Descendants(tree.Root).Single(item => RelativePath(tree.Root, item).Equals(relativePath, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<Item> Descendants(Item folder)
    {
        foreach (var child in folder.Children ?? [])
        {
            yield return child;
            foreach (var descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    private static string RelativePath(Item root, Item item) => item.FullPath[(root.FullPath.TrimEnd('\\').Length + 1)..];

    private static async Task<ItemTree> ScanAsync(IScanner scanner, string scanRootPath)
    {
        var sink = new RecordingSink();
        var outcome = await scanner.ScanAsync(Root(scanRootPath), sink, progress: null, CancellationToken.None);
        Assert.IsTrue(outcome.Completed);
        Assert.AreEqual(scanner is FastScanner ? ScanKind.Fast : ScanKind.Walk, outcome.Kind, "The Fast Scan fell back to a Walk Scan.");

        var builder = new ItemTreeBuilder();
        foreach (var record in sink.Records)
        {
            builder.Add(record);
        }

        return builder.Build();
    }

    private static ScanRoot Root(string path) =>
        new(path, new VolumeInfo(Path.GetPathRoot(path)!, NtfsFixture.VolumeLabel, "NTFS", VolumeKind.Fixed, 0, 0, ""));

    private static ulong QueryJournalId(string volumeRoot)
    {
        var output = Run("fsutil.exe", $"usn queryjournal {volumeRoot.TrimEnd('\\')}");
        var line = output.Split('\n').First(l => l.TrimStart().StartsWith("Usn Journal ID", StringComparison.OrdinalIgnoreCase));
        var hex = line[(line.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim();
        return ulong.Parse(hex.Replace("0x", "", StringComparison.OrdinalIgnoreCase), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }

    private static string Run(string fileName, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{fileName} {arguments} exited with {process.ExitCode}: {output}{error.Result}");
        }

        return output;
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

    private sealed class NullSink : IItemSink
    {
        public void Add(in ItemRecord record)
        {
        }
    }
}
