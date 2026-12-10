using System.Diagnostics;
using System.Globalization;
using SpaceTree.Core;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Scanners.Tests;

/// <summary>
/// Catch-up against the NTFS fixture: after files are created, deleted, renamed, moved, linked and grown, a Catch-up from the
/// change journal must give the same tree as a fresh Fast Scan. Needs administrator rights.
/// </summary>
[TestClass]
[TestCategory("NtfsVolume")]
[DoNotParallelize]
public sealed class NtfsFixtureCatchUpTests
{
    private static string _fixturePath = "";
    private static string _indexFolder = "";

    public TestContext TestContext { get; set; } = null!;

    [ClassInitialize]
    public static void BuildFixture(TestContext context)
    {
        _fixturePath = NtfsFixture.Build();
        _indexFolder = Path.Combine(Path.GetTempPath(), "SpaceTreeCatchUpVolumeTests", Guid.NewGuid().ToString("N"));
        var volumeRoot = NtfsFixture.VolumeRoot();
        Run("fsutil.exe", $"usn createjournal m=33554432 a=4194304 {volumeRoot.TrimEnd('\\')}");
    }

    [ClassCleanup]
    public static void DeleteIndexFolder()
    {
        if (Directory.Exists(_indexFolder))
        {
            Directory.Delete(_indexFolder, recursive: true);
        }
    }

    [TestMethod]
    public async Task given_the_fixture_when_files_change_and_the_volume_is_caught_up_then_the_tree_equals_a_fresh_fast_scan()
    {
        var provider = new WindowsVolumeProvider();
        var volume = provider.GetVolumeFor(_fixturePath);
        var scanRoot = new ScanRoot(_fixturePath, volume);
        var store = new IndexStore(_indexFolder, TimeProvider.System);
        var launch = new LaunchCoordinator(store, provider, _ => new FastScanner(), TimeProvider.System);
        var catchUp = new CatchUpCoordinator(store, NtfsChangeJournal.TryOpen, launch, isAdministrator: true);

        var (tree, outcome) = await FastScanAsync(scanRoot);
        Assert.IsNotNull(outcome.Journal, "The test Volume has no change journal.");
        store.Save(tree, new IndexHeader(volume.IndexKey, scanRoot.Path, ScanKind.Fast, DateTime.UtcNow, outcome.Journal, 0));
        var view = new TreeViewModel(tree);

        Change();
        var result = await catchUp.RunAsync(view, scanRoot, CancellationToken.None);

        Assert.AreEqual(CatchUpOutcome.CaughtUp, result, "The Catch-up fell back to a full Fast Scan.");
        var (fresh, _) = await FastScanAsync(scanRoot);
        AssertSameTree(fresh, tree);

        Assert.IsTrue(store.TryReadHeader(volume.IndexKey, out var header));
        Assert.IsGreaterThan(outcome.Journal.NextUsn, header.Journal!.NextUsn, "The Index's journal position wasn't advanced.");
    }

    [TestMethod]
    public async Task given_a_catch_up_when_nothing_changed_since_then_a_second_catch_up_changes_nothing()
    {
        var provider = new WindowsVolumeProvider();
        var volume = provider.GetVolumeFor(_fixturePath);
        var scanRoot = new ScanRoot(_fixturePath, volume);
        var store = new IndexStore(_indexFolder, TimeProvider.System);
        var catchUp = new CatchUpCoordinator(
            store, NtfsChangeJournal.TryOpen, new LaunchCoordinator(store, provider, _ => new FastScanner(), TimeProvider.System), isAdministrator: true);
        var (tree, outcome) = await FastScanAsync(scanRoot);
        store.Save(tree, new IndexHeader(volume.IndexKey, scanRoot.Path, ScanKind.Fast, DateTime.UtcNow, outcome.Journal, 0));
        var view = new TreeViewModel(tree);

        Assert.AreEqual(CatchUpOutcome.CaughtUp, await catchUp.RunAsync(view, scanRoot, CancellationToken.None));
        var before = Normalise(tree);
        Assert.AreEqual(CatchUpOutcome.CaughtUp, await catchUp.RunAsync(view, scanRoot, CancellationToken.None));

        CollectionAssert.AreEquivalent(before.ToList(), Normalise(tree).ToList());
    }

    [TestMethod]
    public void given_the_journal_when_the_last_record_is_read_then_the_fixup_behaviour_is_logged()
    {
        var volume = new WindowsVolumeProvider().GetVolumeFor(_fixturePath);
        using var journal = NtfsChangeJournal.TryOpen(volume);
        Assert.IsNotNull(journal);
        var file = Path.Combine(_fixturePath, "fixup-probe.txt");
        File.WriteAllBytes(file, new byte[FixtureLayout.TinyFileSize]);
        var id = FileId(file);

        var states = journal.ReadStates([id]);

        Assert.IsTrue(states.Single().Exists);
        Assert.AreEqual(FixtureLayout.TinyFileSize, states.Single().LogicalSize);
        TestContext.WriteLine($"FSCTL_GET_NTFS_FILE_RECORD returned a record that still needed its fixups applied: {journal.LastRecordNeededFixups}");
    }

    /// <summary>Create, delete, rename, move, grow, link and remove: every kind of change, in one window of the journal.</summary>
    private static void Change()
    {
        File.WriteAllBytes(Path.Combine(_fixturePath, "new-file.bin"), new byte[5000]);

        Directory.CreateDirectory(Path.Combine(_fixturePath, "fresh"));
        File.WriteAllBytes(Path.Combine(_fixturePath, "fresh", "inner.txt"), new byte[123]);

        File.Delete(Path.Combine(_fixturePath, FixtureLayout.SizeFile(4097)));
        File.Move(Path.Combine(_fixturePath, FixtureLayout.TinyFile), Path.Combine(_fixturePath, "tiny-renamed.txt"));
        File.Move(Path.Combine(_fixturePath, FixtureLayout.SizeFile(4096)), Path.Combine(_fixturePath, @"links\a\moved.bin"));

        using (var stream = new FileStream(Path.Combine(_fixturePath, FixtureLayout.SizeFile(10_000_000)), FileMode.Append, FileAccess.Write))
        {
            stream.Write(new byte[1024 * 1024]);
        }

        // A second name for the hard-linked file, and the folder holding the first link removed with its content.
        Run("cmd.exe", $"/c mklink /H \"{Path.Combine(_fixturePath, "fresh", "second-link.bin")}\" \"{Path.Combine(_fixturePath, FixtureLayout.HardLinkTarget)}\"");
        Directory.Delete(Path.Combine(_fixturePath, @"links\b"), recursive: true);

        // A folder with children, moved (the children aren't in the journal) and then renamed.
        Directory.Move(Path.Combine(_fixturePath, "sizes"), Path.Combine(_fixturePath, "fresh", "sizes-moved"));
    }

    private static void AssertSameTree(ItemTree expected, ItemTree actual)
    {
        var onlyExpected = Normalise(expected).Except(Normalise(actual)).Order(StringComparer.Ordinal).ToList();
        var onlyActual = Normalise(actual).Except(Normalise(expected)).Order(StringComparer.Ordinal).ToList();
        Assert.IsTrue(
            onlyExpected.Count == 0 && onlyActual.Count == 0,
            "The caught-up tree differs from a fresh Fast Scan (relative path | flags | LogicalSize | SizeOnDisk | LastModifiedUtc | hard-link carrier):\n"
            + string.Concat(onlyExpected.Select(line => $"  fresh only:     {line}\n"))
            + string.Concat(onlyActual.Select(line => $"  caught-up only: {line}\n")));
    }

    /// <summary>
    /// One line per Item below the Scan Root. A folder's date is left out: NTFS writes the date a folder gets when something
    /// in it is created, deleted or renamed to the folder's MFT record some time later, so it can differ by milliseconds
    /// between a Catch-up and a Fast Scan taken after it. The newest date of the files below is still compared.
    /// </summary>
    private static HashSet<string> Normalise(ItemTree tree) =>
        Descendants(tree.Root)
            .Select(item => string.Join(
                " | ",
                RelativePath(tree.Root, item),
                item.Flags,
                item.OwnLogicalSize.ToString(CultureInfo.InvariantCulture),
                item.OwnSizeOnDisk.ToString(CultureInfo.InvariantCulture),
                item.Flags.HasFlag(ItemFlags.Folder) ? "-" : item.LastModifiedUtc.ToString("O", CultureInfo.InvariantCulture),
                item.HardLinkCarrier is { } carrier ? RelativePath(tree.Root, carrier) : "-"))
            .ToHashSet(StringComparer.Ordinal);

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

    private static async Task<(ItemTree Tree, ScanOutcome Outcome)> FastScanAsync(ScanRoot root)
    {
        var sink = new BuilderSink();
        var outcome = await new FastScanner().ScanAsync(root, sink, progress: null, CancellationToken.None);
        Assert.IsTrue(outcome.Completed);
        Assert.AreEqual(ScanKind.Fast, outcome.Kind, "The Fast Scan fell back to a Walk Scan.");
        return (sink.Build(), outcome);
    }

    /// <summary>The file's reference number (record number and sequence number), as the change journal reports it.</summary>
    private static ulong FileId(string path)
    {
        var output = Run("fsutil.exe", $"file queryfileid \"{path}\"");
        var hex = output.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Last().Replace("0x", "", StringComparison.OrdinalIgnoreCase);

        // Newer Windows prints the 128-bit file ID, whose low 64 bits are the NTFS file reference.
        return ulong.Parse(hex.Length > 16 ? hex[^16..] : hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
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

    private sealed class BuilderSink : IItemSink
    {
        private readonly ItemTreeBuilder _builder = new();
        private readonly Lock _lock = new();

        public void Add(in ItemRecord record)
        {
            lock (_lock)
            {
                _builder.Add(record);
            }
        }

        public ItemTree Build()
        {
            lock (_lock)
            {
                return _builder.Build();
            }
        }
    }
}
