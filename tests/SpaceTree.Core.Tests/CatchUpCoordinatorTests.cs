using Moq;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

/// <summary>Catch-up end to end in Core, with a fake change journal: read, validate, apply, store the position, or fall back.</summary>
[TestClass]
[DoNotParallelize]
public sealed class CatchUpCoordinatorTests
{
    private const ulong JournalId = 0xABCD;
    private const ulong Root = 5;
    private const ulong Photos = 30;
    private const ulong Old = 31;
    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly VolumeInfo Volume = new(@"C:\", "Windows", "NTFS", VolumeKind.Fixed, 0, 0, "NTFS-C0FFEE");
    private static readonly ScanRoot ScanRoot = new(@"C:\", Volume);

    private string _folder = null!;
    private DateTimeOffset _now;
    private Mock<TimeProvider> _clock = null!;
    private Mock<IVolumeProvider> _volumes = null!;
    private Mock<IScanner> _scanner = null!;
    private Mock<IChangeJournal> _journal = null!;
    private IndexStore _store = null!;
    private int _journalsOpened;

    [TestInitialize]
    public void SetUp()
    {
        _folder = Path.Combine(Path.GetTempPath(), "SpaceTreeCatchUpTests", Guid.NewGuid().ToString("N"));
        _now = Start;
        _clock = new Mock<TimeProvider>();
        _clock.Setup(c => c.GetUtcNow()).Returns(() => _now);
        _clock.Setup(c => c.LocalTimeZone).Returns(TimeZoneInfo.Utc);
        _volumes = new Mock<IVolumeProvider>();
        _scanner = new Mock<IScanner>();
        _store = new IndexStore(_folder, _clock.Object);
        _journal = new Mock<IChangeJournal>();
        _journal.Setup(j => j.Query()).Returns(new JournalInfo(JournalId, FirstUsn: 10, NextUsn: 500));
        _journal.Setup(j => j.ReadChanges(It.IsAny<JournalPosition>(), It.IsAny<long>()))
            .Returns(new JournalChanges([], new HashSet<ulong>()));
        _journal.Setup(j => j.ReadStates(It.IsAny<IReadOnlyList<ulong>>())).Returns([]);
    }

    [TestCleanup]
    public void TearDown()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private LaunchCoordinator CreateLaunch() => new(_store, _volumes.Object, _ => _scanner.Object, _clock.Object);

    private CatchUpCoordinator CreateCoordinator(bool isAdministrator = true) =>
        new(_store, _ => { _journalsOpened++; return _journal.Object; }, CreateLaunch(), isAdministrator);

    private static ItemRecord[] Records() =>
    [
        new(Root, 0, @"C:\", 0, 0, Modified, ItemFlags.Folder, Root),
        new(Photos, Root, "Photos", 0, 0, Modified, ItemFlags.Folder, Photos),
        new(Old, Photos, "old.jpg", 100, 100, Modified, ItemFlags.None, Old),
    ];

    private static ItemTree Build(params ItemRecord[] records)
    {
        var builder = new ItemTreeBuilder();
        foreach (var record in records)
        {
            builder.Add(record);
        }

        return builder.Build();
    }

    /// <summary>Saves the Index of the tree as a Fast Scan left it, with the journal position (id, 100), and returns a Stale view of it.</summary>
    private TreeViewModel StaleView(JournalPosition? position = null, bool withJournal = true)
    {
        _store.Save(Build(Records()), new IndexHeader(Volume.IndexKey, ScanRoot.Path, ScanKind.Fast, Start.UtcDateTime, withJournal ? position ?? new JournalPosition(JournalId, 100) : null, 0));
        Assert.IsTrue(_store.TryLoad(Volume.IndexKey, out var tree, out _));
        var view = new TreeViewModel(tree);
        view.MarkStale(Start);
        return view;
    }

    private void ChangesAre(IReadOnlyList<ulong> fileIds, IReadOnlyList<FileState> states, params ulong[] created)
    {
        _journal.Setup(j => j.ReadChanges(It.IsAny<JournalPosition>(), It.IsAny<long>())).Returns(new JournalChanges(fileIds, new HashSet<ulong>(created)));
        _journal.Setup(j => j.ReadStates(It.IsAny<IReadOnlyList<ulong>>())).Returns(states);
    }

    private void ScannerFindsTheNewTree()
    {
        _scanner.Setup(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns((ScanRoot _, IItemSink sink, IProgress<ScanProgress>? _, CancellationToken _) =>
            {
                sink.Add(new ItemRecord(Root, 0, @"C:\", 0, 0, Modified, ItemFlags.Folder, Root));
                sink.Add(new ItemRecord(77, Root, "from-the-scan.bin", 9, 9, Modified, ItemFlags.None, 77));
                return Task.FromResult(new ScanOutcome(ScanKind.Fast, true, new JournalPosition(JournalId, 600)));
            });
    }

    private static string[] Names(TreeViewModel view) => view.Rows.Select(r => r.Name).ToArray();

    private JournalPosition? StoredPosition() => _store.TryReadHeader(Volume.IndexKey, out var header) ? header.Journal : null;

    private void AssertFellBackToAFastScan(TreeViewModel view, CatchUpOutcome outcome)
    {
        Assert.AreEqual(CatchUpOutcome.FullScanned, outcome);
        _scanner.Verify(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()), Times.Once);
        CollectionAssert.Contains(Names(view), "from-the-scan.bin");
        Assert.IsFalse(view.IsStale);
        Assert.AreEqual(new JournalPosition(JournalId, 600), StoredPosition());
    }

    [TestMethod]
    public async Task given_a_new_file_in_the_journal_when_caught_up_then_it_is_shown_and_the_stale_mark_clears()
    {
        var view = StaleView();
        ChangesAre([40], [new FileState(40, true, [(Photos, "new.jpg")], 700, 700, Modified, ItemFlags.None)], 40);

        var outcome = await CreateCoordinator().RunAsync(view, ScanRoot, CancellationToken.None);

        Assert.AreEqual(CatchUpOutcome.CaughtUp, outcome);
        view.Expand(view.Rows.Single(r => r.Name == "Photos"));
        CollectionAssert.AreEqual(new[] { @"C:\", "Photos", "new.jpg", "old.jpg" }, Names(view));
        Assert.IsFalse(view.IsStale);
        _scanner.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task given_a_catch_up_when_it_applied_changes_then_the_new_journal_position_is_stored_in_the_index()
    {
        var view = StaleView();
        ChangesAre([40], [new FileState(40, true, [(Photos, "new.jpg")], 700, 700, Modified, ItemFlags.None)], 40);

        await CreateCoordinator().RunAsync(view, ScanRoot, CancellationToken.None);

        Assert.AreEqual(new JournalPosition(JournalId, 500), StoredPosition());
        Assert.IsTrue(_store.TryLoad(Volume.IndexKey, out var saved, out var header));
        Assert.AreEqual(ScanKind.Fast, header.ScanKind);
        Assert.AreEqual(800L, saved.Root.SizeOnDisk);
    }

    [TestMethod]
    public async Task given_a_catch_up_when_it_reads_then_it_reads_from_the_stored_position_up_to_the_next_usn_noted_first()
    {
        var view = StaleView(new JournalPosition(JournalId, 123));

        await CreateCoordinator().RunAsync(view, ScanRoot, CancellationToken.None);

        _journal.Verify(j => j.ReadChanges(new JournalPosition(JournalId, 123), 500), Times.Once);
    }

    [TestMethod]
    public async Task given_no_changes_when_caught_up_then_the_stale_mark_clears_and_nothing_is_saved()
    {
        var view = StaleView();

        var outcome = await CreateCoordinator().RunAsync(view, ScanRoot, CancellationToken.None);

        Assert.AreEqual(CatchUpOutcome.CaughtUp, outcome);
        Assert.IsFalse(view.IsStale);
        Assert.AreEqual(new JournalPosition(JournalId, 100), StoredPosition());
        _journal.Verify(j => j.ReadStates(It.IsAny<IReadOnlyList<ulong>>()), Times.Never);
    }

    [TestMethod]
    public async Task given_ntfs_metadata_files_in_the_journal_when_caught_up_then_their_states_are_not_read()
    {
        var view = StaleView();
        ChangesAre([0, 2, 5, 11, 23, 24, 40], []);
        IReadOnlyList<ulong>? asked = null;
        _journal.Setup(j => j.ReadStates(It.IsAny<IReadOnlyList<ulong>>())).Callback<IReadOnlyList<ulong>>(ids => asked = ids).Returns([]);

        await CreateCoordinator().RunAsync(view, ScanRoot, CancellationToken.None);

        CollectionAssert.AreEqual(new ulong[] { 5, 24, 40 }, asked!.ToArray());
    }

    [TestMethod]
    public async Task given_changed_files_when_caught_up_then_the_folders_they_were_in_are_read_too_so_folder_dates_follow()
    {
        var view = StaleView();
        var later = Modified.AddDays(3);
        _journal.Setup(j => j.ReadChanges(It.IsAny<JournalPosition>(), It.IsAny<long>()))
            .Returns(new JournalChanges([Old], new HashSet<ulong>(), [Photos, Photos, 11]));
        IReadOnlyList<ulong>? asked = null;
        _journal.Setup(j => j.ReadStates(It.IsAny<IReadOnlyList<ulong>>()))
            .Callback<IReadOnlyList<ulong>>(ids => asked = ids)
            .Returns([new FileState(Photos, true, [(Root, "Photos")], 0, 0, later, ItemFlags.Folder)]);

        await CreateCoordinator().RunAsync(view, ScanRoot, CancellationToken.None);

        CollectionAssert.AreEqual(new[] { Old, Photos }, asked!.ToArray());
        Assert.AreEqual(later, view.Tree!.Root.LastModifiedUtc);
    }

    [TestMethod]
    public async Task given_no_journal_when_caught_up_then_a_full_fast_scan_runs_instead()
    {
        var view = StaleView();
        _journal.Setup(j => j.Query()).Returns((JournalInfo?)null);
        ScannerFindsTheNewTree();

        var outcome = await CreateCoordinator().RunAsync(view, ScanRoot, CancellationToken.None);

        AssertFellBackToAFastScan(view, outcome);
    }

    [TestMethod]
    public async Task given_a_busy_queue_when_catch_up_falls_back_then_the_full_scan_waits_its_turn_as_the_owner()
    {
        var view = StaleView();
        _journal.Setup(j => j.Query()).Returns((JournalInfo?)null);
        ScannerFindsTheNewTree();
        var queue = new ScanQueue();
        var busy = new TaskCompletionSource();
        var other = queue.EnqueueAsync("other", _ => busy.Task, CancellationToken.None);
        var coordinator = new CatchUpCoordinator(_store, _ => _journal.Object, new LaunchCoordinator(_store, _volumes.Object, _ => _scanner.Object, _clock.Object, queue), isAdministrator: true);
        var owner = new object();

        var run = coordinator.RunAsync(view, ScanRoot, CancellationToken.None, owner);
        await WaitUntilAsync(() => queue.PositionOf(owner) == 1);

        _scanner.Verify(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()), Times.Never);
        busy.SetResult();
        await other;
        AssertFellBackToAFastScan(view, await run);
        Assert.AreEqual(-1, queue.PositionOf(owner));
    }

    [TestMethod]
    public async Task given_a_busy_queue_when_a_catch_up_does_not_fall_back_then_it_does_not_queue()
    {
        var view = StaleView();
        var queue = new ScanQueue();
        var busy = new TaskCompletionSource();
        var other = queue.EnqueueAsync("other", _ => busy.Task, CancellationToken.None);
        var coordinator = new CatchUpCoordinator(_store, _ => _journal.Object, new LaunchCoordinator(_store, _volumes.Object, _ => _scanner.Object, _clock.Object, queue), isAdministrator: true);

        var outcome = await coordinator.RunAsync(view, ScanRoot, CancellationToken.None, new object());

        Assert.AreEqual(CatchUpOutcome.CaughtUp, outcome);
        Assert.AreEqual(1, queue.PositionOf("other") + 1);
        busy.SetResult();
        await other;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.IsTrue(condition());
    }

    [TestMethod]
    public async Task given_a_journal_that_cannot_be_opened_when_caught_up_then_a_full_fast_scan_runs_instead()
    {
        var view = StaleView();
        ScannerFindsTheNewTree();
        var coordinator = new CatchUpCoordinator(_store, _ => null, CreateLaunch(), isAdministrator: true);

        var outcome = await coordinator.RunAsync(view, ScanRoot, CancellationToken.None);

        AssertFellBackToAFastScan(view, outcome);
    }

    [TestMethod]
    public async Task given_a_different_journal_id_when_caught_up_then_a_full_fast_scan_runs_instead()
    {
        var view = StaleView();
        _journal.Setup(j => j.Query()).Returns(new JournalInfo(JournalId + 1, 10, 500));
        ScannerFindsTheNewTree();

        var outcome = await CreateCoordinator().RunAsync(view, ScanRoot, CancellationToken.None);

        AssertFellBackToAFastScan(view, outcome);
    }

    [TestMethod]
    public async Task given_a_stored_position_older_than_the_journal_when_caught_up_then_a_full_fast_scan_runs_instead()
    {
        var view = StaleView(new JournalPosition(JournalId, 9));
        ScannerFindsTheNewTree();

        var outcome = await CreateCoordinator().RunAsync(view, ScanRoot, CancellationToken.None);

        AssertFellBackToAFastScan(view, outcome);
    }

    [TestMethod]
    public async Task given_a_stored_position_past_the_journal_when_caught_up_then_a_full_fast_scan_runs_instead()
    {
        var view = StaleView(new JournalPosition(JournalId, 501));
        ScannerFindsTheNewTree();

        var outcome = await CreateCoordinator().RunAsync(view, ScanRoot, CancellationToken.None);

        AssertFellBackToAFastScan(view, outcome);
    }

    [TestMethod]
    public async Task given_a_journal_that_overflows_while_reading_when_caught_up_then_a_full_fast_scan_runs_instead()
    {
        var view = StaleView();
        _journal.Setup(j => j.ReadChanges(It.IsAny<JournalPosition>(), It.IsAny<long>())).Returns((JournalChanges?)null);
        ScannerFindsTheNewTree();

        var outcome = await CreateCoordinator().RunAsync(view, ScanRoot, CancellationToken.None);

        AssertFellBackToAFastScan(view, outcome);
    }

    [TestMethod]
    public async Task given_more_than_50000_changed_files_when_caught_up_then_a_full_fast_scan_runs_instead()
    {
        var view = StaleView();
        ChangesAre([.. Enumerable.Range(100, CatchUpCoordinator.MaxChangedFiles + 1).Select(i => (ulong)i)], []);
        ScannerFindsTheNewTree();

        var outcome = await CreateCoordinator().RunAsync(view, ScanRoot, CancellationToken.None);

        AssertFellBackToAFastScan(view, outcome);
        _journal.Verify(j => j.ReadStates(It.IsAny<IReadOnlyList<ulong>>()), Times.Never);
    }

    [TestMethod]
    public async Task given_exactly_50000_changed_files_when_caught_up_then_no_full_scan_runs()
    {
        var view = StaleView();
        ChangesAre([.. Enumerable.Range(100, CatchUpCoordinator.MaxChangedFiles).Select(i => (ulong)i)], []);

        var outcome = await CreateCoordinator().RunAsync(view, ScanRoot, CancellationToken.None);

        Assert.AreEqual(CatchUpOutcome.CaughtUp, outcome);
        _scanner.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task given_an_index_from_a_walk_scan_without_a_journal_position_when_caught_up_then_a_full_fast_scan_runs_instead()
    {
        var view = StaleView(withJournal: false);
        ScannerFindsTheNewTree();

        var outcome = await CreateCoordinator().RunAsync(view, ScanRoot, CancellationToken.None);

        AssertFellBackToAFastScan(view, outcome);
    }

    [TestMethod]
    public async Task given_states_that_cannot_be_read_when_caught_up_then_a_full_fast_scan_runs_instead()
    {
        var view = StaleView();
        ChangesAre([40], []);
        _journal.Setup(j => j.ReadStates(It.IsAny<IReadOnlyList<ulong>>())).Throws(new IOException("record unreadable"));
        ScannerFindsTheNewTree();

        var outcome = await CreateCoordinator().RunAsync(view, ScanRoot, CancellationToken.None);

        AssertFellBackToAFastScan(view, outcome);
    }

    [TestMethod]
    public async Task given_a_folder_that_moved_in_from_outside_when_caught_up_then_a_full_fast_scan_runs_instead()
    {
        var view = StaleView();
        ChangesAre([50], [new FileState(50, true, [(Photos, "from-elsewhere")], 0, 0, Modified, ItemFlags.Folder)]);
        ScannerFindsTheNewTree();

        var outcome = await CreateCoordinator().RunAsync(view, ScanRoot, CancellationToken.None);

        AssertFellBackToAFastScan(view, outcome);
    }

    [TestMethod]
    public async Task given_a_view_filled_by_a_live_scan_when_the_journal_cannot_be_used_then_the_caller_is_told_to_scan_live()
    {
        _journal.Setup(j => j.Query()).Returns((JournalInfo?)null);
        _store.Save(Build(Records()), new IndexHeader(Volume.IndexKey, ScanRoot.Path, ScanKind.Fast, Start.UtcDateTime, new JournalPosition(JournalId, 100), 0));
        var live = new TreeViewModel();
        var scanner = new Mock<IScanner>();
        scanner.Setup(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns((ScanRoot _, IItemSink sink, IProgress<ScanProgress>? _, CancellationToken _) =>
            {
                foreach (var record in Records())
                {
                    sink.Add(record);
                }

                return Task.FromResult(new ScanOutcome(ScanKind.Fast, true, null));
            });
        await live.ScanAsync(scanner.Object, ScanRoot);
        live.ApplyPendingRecords(TimeSpan.FromSeconds(5));

        var outcome = await CreateCoordinator().RunAsync(live, ScanRoot, CancellationToken.None);

        Assert.AreEqual(CatchUpOutcome.NeedsLiveScan, outcome);
    }

    [TestMethod]
    public async Task given_a_view_filled_by_a_live_scan_when_caught_up_then_the_tree_is_updated_in_place()
    {
        _store.Save(Build(Records()), new IndexHeader(Volume.IndexKey, ScanRoot.Path, ScanKind.Fast, Start.UtcDateTime, new JournalPosition(JournalId, 100), 0));
        var live = new TreeViewModel();
        var scanner = new Mock<IScanner>();
        scanner.Setup(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns((ScanRoot _, IItemSink sink, IProgress<ScanProgress>? _, CancellationToken _) =>
            {
                foreach (var record in Records())
                {
                    sink.Add(record);
                }

                return Task.FromResult(new ScanOutcome(ScanKind.Fast, true, null));
            });
        await live.ScanAsync(scanner.Object, ScanRoot);
        live.ApplyPendingRecords(TimeSpan.FromSeconds(5));
        ChangesAre([Old], [new FileState(Old, false, [], 0, 0, DateTime.MinValue, ItemFlags.None)]);

        var outcome = await CreateCoordinator().RunAsync(live, ScanRoot, CancellationToken.None);

        Assert.AreEqual(CatchUpOutcome.CaughtUp, outcome);
        Assert.AreEqual(0L, live.Tree!.Root.SizeOnDisk);
    }

    [TestMethod]
    public async Task given_a_scan_in_progress_when_caught_up_then_nothing_is_done()
    {
        var live = new TreeViewModel();
        var scanner = new Mock<IScanner>();
        scanner.Setup(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns(new TaskCompletionSource<ScanOutcome>().Task);
        _ = live.ScanAsync(scanner.Object, ScanRoot);

        var outcome = await CreateCoordinator().RunAsync(live, ScanRoot, CancellationToken.None);

        Assert.AreEqual(CatchUpOutcome.Skipped, outcome);
        Assert.AreEqual(0, _journalsOpened);
    }

    [TestMethod]
    public async Task given_a_cancelled_token_when_caught_up_then_nothing_is_done()
    {
        var view = StaleView();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var outcome = await CreateCoordinator().RunAsync(view, ScanRoot, cancelled.Token);

        Assert.AreEqual(CatchUpOutcome.Skipped, outcome);
        Assert.AreEqual(0, _journalsOpened);
    }

    [TestMethod]
    public void given_administrator_on_local_ntfs_when_asked_then_catch_up_is_available_and_otherwise_not()
    {
        var usb = Volume with { FileSystem = "FAT32", RootPath = @"E:\" };
        var network = Volume with { Kind = VolumeKind.Network };

        Assert.IsTrue(CreateCoordinator(isAdministrator: true).IsAvailableFor(Volume));
        Assert.IsFalse(CreateCoordinator(isAdministrator: false).IsAvailableFor(Volume));
        Assert.IsFalse(CreateCoordinator(isAdministrator: true).IsAvailableFor(usb));
        Assert.IsFalse(CreateCoordinator(isAdministrator: true).IsAvailableFor(network));
    }

    [TestMethod]
    public async Task given_administrator_on_ntfs_when_the_stale_view_is_updated_then_a_catch_up_runs_instead_of_a_scan()
    {
        var view = StaleView();
        ChangesAre([40], [new FileState(40, true, [(Photos, "new.jpg")], 700, 700, Modified, ItemFlags.None)], 40);

        await CreateCoordinator().UpdateStaleAsync(view, ScanRoot, CancellationToken.None);

        Assert.IsFalse(view.IsStale);
        Assert.AreEqual(1, _journalsOpened);
        _scanner.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task given_no_administrator_rights_when_the_stale_view_is_updated_then_a_background_scan_runs()
    {
        var view = StaleView();
        ScannerFindsTheNewTree();

        await CreateCoordinator(isAdministrator: false).UpdateStaleAsync(view, ScanRoot, CancellationToken.None);

        Assert.IsFalse(view.IsStale);
        CollectionAssert.Contains(Names(view), "from-the-scan.bin");
        Assert.AreEqual(0, _journalsOpened);
    }

    [TestMethod]
    public async Task given_a_stale_view_when_the_catch_up_is_cancelled_then_the_update_is_marked_failed()
    {
        var view = StaleView();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await CreateCoordinator().UpdateStaleAsync(view, ScanRoot, cancelled.Token);

        Assert.IsTrue(view.IsStale);
        StringAssert.Contains(view.Banner, "update failed");
    }
}
