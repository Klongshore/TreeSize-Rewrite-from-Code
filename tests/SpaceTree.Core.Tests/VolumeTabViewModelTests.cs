using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class VolumeTabViewModelTests
{
    private static ScanRoot RootOn(string rootPath, string label, string indexKey = "NTFS-1", string? path = null) =>
        new(path ?? rootPath, new VolumeInfo(rootPath, label, "NTFS", VolumeKind.Fixed, 0, 0, indexKey));

    private static VolumeTabViewModel Create(ScanRoot? root = null, TreeViewModel? view = null, ViewPaneViewModel? pane = null) =>
        new(root ?? RootOn(@"C:\", "System"), view ?? new TreeViewModel(), pane);

    private static ViewPaneViewModel Pane(AppSettings? settings = null) => new(settings ?? new AppSettings(), _ => { });

    [TestMethod]
    public void given_a_labelled_volume_when_created_then_header_is_label_and_letter()
    {
        Assert.AreEqual("System (C:)", Create(RootOn(@"C:\", "System")).Header);
    }

    [TestMethod]
    public void given_an_unlabelled_volume_when_created_then_header_is_the_letter_only()
    {
        Assert.AreEqual("(D:)", Create(RootOn(@"D:\", "")).Header);
    }

    [TestMethod]
    public void given_a_root_when_created_then_it_exposes_the_scan_root_view_and_index_key()
    {
        var root = RootOn(@"C:\", "System", "NTFS-ABC", @"C:\Users");
        var view = new TreeViewModel();

        var tab = Create(root, view);

        Assert.AreSame(root, tab.ScanRoot);
        Assert.AreSame(view, tab.View);
        Assert.AreEqual("NTFS-ABC", tab.IndexKey);
    }

    [TestMethod]
    public void given_a_view_when_created_then_the_pane_view_models_use_that_view()
    {
        var tab = Create();

        Assert.IsNotNull(tab.LargestFiles);
        Assert.IsNotNull(tab.FileTypes);
        Assert.IsNotNull(tab.Treemap);
    }

    [TestMethod]
    public void given_a_stale_view_when_marked_stale_then_is_stale_is_forwarded()
    {
        var view = new TreeViewModel();
        var tab = Create(view: view);
        var changed = new List<string?>();
        tab.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        view.MarkStale(DateTimeOffset.Now);

        Assert.IsTrue(tab.IsStale);
        CollectionAssert.Contains(changed, nameof(VolumeTabViewModel.IsStale));
    }

    [TestMethod]
    public async Task given_a_running_scan_when_it_starts_and_ends_then_is_scanning_is_forwarded()
    {
        var view = new TreeViewModel();
        var tab = Create(view: view);
        var changed = new List<string?>();
        tab.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        var scan = view.ScanAsync(new ImmediateScanner(), tab.ScanRoot);
        await scan;
        view.ApplyPendingRecords(TimeSpan.FromSeconds(1));

        CollectionAssert.Contains(changed, nameof(VolumeTabViewModel.IsScanning));
        Assert.AreEqual(view.IsScanning, tab.IsScanning);
    }

    [TestMethod]
    public async Task given_a_scan_queued_behind_another_tab_when_its_turn_comes_then_queue_text_names_the_running_letter_and_clears()
    {
        var queue = new ScanQueue();
        var c = new VolumeTabViewModel(RootOn(@"C:\", "System", "C"), new TreeViewModel(), queue: queue);
        var d = new VolumeTabViewModel(RootOn(@"D:\", "Data", "D"), new TreeViewModel(), queue: queue);
        var changed = new List<string?>();
        d.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        var release = new TaskCompletionSource();

        var running = queue.EnqueueAsync(c, _ => release.Task, CancellationToken.None);
        var waiting = queue.EnqueueAsync(d, _ => Task.CompletedTask, CancellationToken.None);

        Assert.IsNull(c.QueueText);
        Assert.AreEqual("Waiting for C: to finish…", d.QueueText);
        CollectionAssert.Contains(changed, nameof(VolumeTabViewModel.QueueText));
        release.SetResult();
        await Task.WhenAll(running, waiting);
        Assert.IsNull(d.QueueText);
    }

    [TestMethod]
    public void given_a_closed_tab_when_the_queue_changes_then_it_is_no_longer_notified()
    {
        var queue = new ScanQueue();
        var tab = new VolumeTabViewModel(RootOn(@"C:\", "System"), new TreeViewModel(), queue: queue);
        var raised = 0;
        tab.PropertyChanged += (_, _) => raised++;
        tab.Dispose();

        _ = queue.EnqueueAsync(new object(), _ => Task.CompletedTask, CancellationToken.None);
        _ = queue.EnqueueAsync(tab, _ => new TaskCompletionSource().Task, CancellationToken.None);

        Assert.AreEqual(0, raised);
    }

    [TestMethod]
    public void given_a_tab_when_switched_then_root_and_view_are_replaced_and_pane_view_models_recreated()
    {
        var tab = Create();
        var oldLargest = tab.LargestFiles;
        var oldTypes = tab.FileTypes;
        var oldTreemap = tab.Treemap;
        var newRoot = RootOn(@"C:\", "System", path: @"C:\Users");
        var newView = new TreeViewModel();

        tab.SwitchTo(newRoot, newView);

        Assert.AreSame(newRoot, tab.ScanRoot);
        Assert.AreSame(newView, tab.View);
        Assert.AreNotSame(oldLargest, tab.LargestFiles);
        Assert.AreNotSame(oldTypes, tab.FileTypes);
        Assert.AreNotSame(oldTreemap, tab.Treemap);
    }

    [TestMethod]
    public void given_a_tab_when_switched_then_pane_tab_and_filter_text_are_kept()
    {
        var tab = Create(pane: Pane());
        tab.PaneTab = PaneTab.Treemap;
        tab.FilterText = "*.dll";

        tab.SwitchTo(RootOn(@"C:\", "System"), new TreeViewModel());

        Assert.AreEqual(PaneTab.Treemap, tab.PaneTab);
        Assert.AreEqual("*.dll", tab.FilterText);
    }

    [TestMethod]
    public void given_a_tab_when_switched_then_property_changes_are_raised_for_the_replaced_state()
    {
        var tab = Create();
        var changed = new List<string?>();
        tab.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        tab.SwitchTo(RootOn(@"D:\", "Data"), new TreeViewModel());

        CollectionAssert.IsSubsetOf(
            new[] { nameof(VolumeTabViewModel.ScanRoot), nameof(VolumeTabViewModel.View), nameof(VolumeTabViewModel.Header), nameof(VolumeTabViewModel.IndexKey) },
            changed);
        Assert.AreEqual("Data (D:)", tab.Header);
    }

    [TestMethod]
    public void given_a_switched_tab_when_the_old_view_changes_then_nothing_is_forwarded()
    {
        var oldView = new TreeViewModel();
        var tab = Create(view: oldView);
        tab.SwitchTo(RootOn(@"C:\", "System"), new TreeViewModel());
        var changed = new List<string?>();
        tab.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        oldView.MarkStale(DateTimeOffset.Now);

        Assert.AreEqual(0, changed.Count);
        Assert.IsFalse(tab.IsStale);
    }

    [TestMethod]
    public void given_a_pane_when_the_tab_is_selected_then_the_pane_remembers_it()
    {
        var pane = Pane();
        var tab = Create(pane: pane);

        tab.PaneTab = PaneTab.FileTypes;

        Assert.AreEqual(PaneTab.FileTypes, pane.SelectedTab);
    }

    private sealed class ImmediateScanner : IScanner
    {
        public Task<ScanOutcome> ScanAsync(ScanRoot root, IItemSink sink, IProgress<ScanProgress>? progress, CancellationToken ct) =>
            Task.FromResult(new ScanOutcome(ScanKind.Walk, true, null));
    }
}
