using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class VolumeTabsViewModelTests
{
    private static ScanRoot RootOn(string rootPath, string indexKey, string? path = null) =>
        new(path ?? rootPath, new VolumeInfo(rootPath, "", "NTFS", VolumeKind.Fixed, 0, 0, indexKey));

    private static VolumeTabViewModel Open(VolumeTabsViewModel tabs, ScanRoot root) => tabs.Open(root, _ => new TreeViewModel());

    [TestMethod]
    public void given_no_tabs_when_a_volume_is_opened_then_a_tab_is_added_and_selected()
    {
        var tabs = new VolumeTabsViewModel();

        var tab = Open(tabs, RootOn(@"C:\", "C"));

        CollectionAssert.AreEqual(new[] { tab }, tabs.Tabs);
        Assert.AreSame(tab, tabs.SelectedTab);
    }

    [TestMethod]
    public void given_a_tab_when_another_volume_is_opened_then_a_second_tab_is_added_at_the_end_and_selected()
    {
        var tabs = new VolumeTabsViewModel();
        var c = Open(tabs, RootOn(@"C:\", "C"));

        var e = Open(tabs, RootOn(@"E:\", "E"));

        CollectionAssert.AreEqual(new[] { c, e }, tabs.Tabs);
        Assert.AreSame(e, tabs.SelectedTab);
    }

    [TestMethod]
    public void given_a_tab_when_a_folder_on_the_same_volume_is_opened_then_that_tab_switches_and_is_selected()
    {
        var tabs = new VolumeTabsViewModel();
        var c = Open(tabs, RootOn(@"C:\", "C"));
        Open(tabs, RootOn(@"E:\", "E"));
        var users = RootOn(@"C:\", "C", @"C:\Users");
        var view = new TreeViewModel();

        var result = tabs.Open(users, _ => view);

        Assert.AreSame(c, result);
        Assert.HasCount(2, tabs.Tabs);
        Assert.AreSame(c, tabs.SelectedTab);
        Assert.AreSame(users, c.ScanRoot);
        Assert.AreSame(view, c.View);
    }

    [TestMethod]
    public void given_index_keys_that_differ_only_in_case_when_opened_then_they_are_different_volumes()
    {
        var tabs = new VolumeTabsViewModel();
        Open(tabs, RootOn(@"C:\", "abc"));

        Open(tabs, RootOn(@"D:\", "ABC"));

        Assert.HasCount(2, tabs.Tabs);
    }

    [TestMethod]
    public void given_an_open_when_the_view_is_created_then_it_is_created_once_from_the_scan_root()
    {
        var tabs = new VolumeTabsViewModel();
        var root = RootOn(@"C:\", "C");
        var created = new List<ScanRoot>();

        tabs.Open(root, r => { created.Add(r); return new TreeViewModel(); });

        CollectionAssert.AreEqual(new[] { root }, created);
    }

    [TestMethod]
    public void given_three_tabs_when_the_middle_one_closes_then_the_right_neighbour_is_selected()
    {
        var tabs = new VolumeTabsViewModel();
        var a = Open(tabs, RootOn(@"C:\", "C"));
        var b = Open(tabs, RootOn(@"D:\", "D"));
        var c = Open(tabs, RootOn(@"E:\", "E"));
        tabs.SelectedTab = b;

        tabs.Close(b);

        CollectionAssert.AreEqual(new[] { a, c }, tabs.Tabs);
        Assert.AreSame(c, tabs.SelectedTab);
    }

    [TestMethod]
    public void given_the_last_tab_selected_when_it_closes_then_the_left_neighbour_is_selected()
    {
        var tabs = new VolumeTabsViewModel();
        var a = Open(tabs, RootOn(@"C:\", "C"));
        var b = Open(tabs, RootOn(@"D:\", "D"));

        tabs.Close(b);

        Assert.AreSame(a, tabs.SelectedTab);
    }

    [TestMethod]
    public void given_the_only_tab_when_it_closes_then_nothing_is_selected()
    {
        var tabs = new VolumeTabsViewModel();
        var a = Open(tabs, RootOn(@"C:\", "C"));

        tabs.Close(a);

        Assert.IsEmpty(tabs.Tabs);
        Assert.IsNull(tabs.SelectedTab);
    }

    [TestMethod]
    public void given_a_background_tab_when_it_closes_then_the_selection_stays()
    {
        var tabs = new VolumeTabsViewModel();
        var a = Open(tabs, RootOn(@"C:\", "C"));
        var b = Open(tabs, RootOn(@"D:\", "D"));

        tabs.Close(a);

        Assert.AreSame(b, tabs.SelectedTab);
    }

    [TestMethod]
    public void given_a_tab_when_it_closes_then_tab_closing_is_raised_before_it_is_removed()
    {
        var tabs = new VolumeTabsViewModel();
        var a = Open(tabs, RootOn(@"C:\", "C"));
        VolumeTabViewModel? closing = null;
        var stillThere = false;
        tabs.TabClosing += (_, t) => { closing = t; stillThere = tabs.Tabs.Contains(t); };

        tabs.Close(a);

        Assert.AreSame(a, closing);
        Assert.IsTrue(stillThere);
    }

    [TestMethod]
    public void given_a_tab_that_is_not_open_when_closed_then_nothing_happens()
    {
        var tabs = new VolumeTabsViewModel();
        var a = Open(tabs, RootOn(@"C:\", "C"));
        var raised = 0;
        tabs.TabClosing += (_, _) => raised++;
        tabs.TabsChanged += (_, _) => raised++;
        var stranger = new VolumeTabViewModel(RootOn(@"D:\", "D"), new TreeViewModel());

        tabs.Close(stranger);

        Assert.AreEqual(0, raised);
        Assert.AreSame(a, tabs.SelectedTab);
    }

    [TestMethod]
    public void given_tabs_when_opened_closed_and_selected_then_tabs_changed_is_raised_each_time()
    {
        var tabs = new VolumeTabsViewModel();
        var raised = 0;
        tabs.TabsChanged += (_, _) => raised++;

        var a = Open(tabs, RootOn(@"C:\", "C"));
        var afterOpen = raised;
        var b = Open(tabs, RootOn(@"D:\", "D"));
        raised = 0;
        tabs.SelectedTab = a;
        var afterSelect = raised;
        raised = 0;
        tabs.Close(b);

        Assert.IsGreaterThan(0, afterOpen);
        Assert.AreEqual(1, afterSelect);
        Assert.IsGreaterThan(0, raised);
    }

    [TestMethod]
    public void given_the_same_selection_when_set_again_then_tabs_changed_is_not_raised()
    {
        var tabs = new VolumeTabsViewModel();
        var a = Open(tabs, RootOn(@"C:\", "C"));
        var raised = 0;
        tabs.TabsChanged += (_, _) => raised++;

        tabs.SelectedTab = a;

        Assert.AreEqual(0, raised);
    }

    [TestMethod]
    public void given_a_tab_when_the_selection_is_cleared_then_nothing_is_selected()
    {
        var tabs = new VolumeTabsViewModel();
        Open(tabs, RootOn(@"C:\", "C"));

        tabs.SelectedTab = null;

        Assert.IsNull(tabs.SelectedTab);
    }

    [TestMethod]
    public void given_two_tabs_when_switching_between_them_then_each_keeps_its_filter_text_and_pane_tab()
    {
        var tabs = new VolumeTabsViewModel();
        var c = Open(tabs, RootOn(@"C:\", "C"));
        c.FilterText = "*.dll";
        c.PaneTab = PaneTab.Treemap;
        var e = Open(tabs, RootOn(@"E:\", "E"));
        e.FilterText = "photos";
        e.PaneTab = PaneTab.FileTypes;

        tabs.SelectedTab = c;
        tabs.SelectedTab = e;
        tabs.SelectedTab = c;

        Assert.AreEqual("*.dll", c.FilterText);
        Assert.AreEqual(PaneTab.Treemap, c.PaneTab);
        Assert.AreEqual("photos", e.FilterText);
        Assert.AreEqual(PaneTab.FileTypes, e.PaneTab);
    }

    private static VolumeInfo Vol(string rootPath, VolumeKind kind = VolumeKind.Fixed) => new(rootPath, "", "NTFS", kind, 0, 0, rootPath[..1]);

    [TestMethod]
    public void given_volumes_when_scan_all_local_then_a_tab_is_opened_and_a_scan_started_per_fixed_volume_in_letter_order()
    {
        var tabs = new VolumeTabsViewModel();
        var started = new List<string>();

        tabs.ScanAllLocal([Vol(@"E:\"), Vol(@"F:\", VolumeKind.Removable), Vol(@"C:\"), Vol(@"D:\", VolumeKind.Network)],
            _ => new TreeViewModel(), (_, root) => started.Add(root.Path));

        CollectionAssert.AreEqual(new[] { @"C:\", @"E:\" }, started);
        CollectionAssert.AreEqual(new[] { "(C:)", "(E:)" }, tabs.Tabs.Select(t => t.Header).ToArray());
        Assert.AreSame(tabs.Tabs[1], tabs.SelectedTab);
    }

    [TestMethod]
    public void given_a_tab_that_is_scanning_or_queued_when_scan_all_local_then_it_is_skipped()
    {
        var queue = new ScanQueue();
        var tabs = new VolumeTabsViewModel(queue: queue);
        var scanning = new TreeViewModel();
        var c = tabs.Open(RootOn(@"C:\", "C"), _ => scanning);
        _ = scanning.ScanAsync(new Moq.Mock<IScanner>().Object, c.ScanRoot);
        var d = tabs.Open(RootOn(@"D:\", "D"), _ => new TreeViewModel());
        _ = queue.EnqueueAsync(new object(), _ => new TaskCompletionSource().Task, CancellationToken.None);
        _ = queue.EnqueueAsync(d, _ => Task.CompletedTask, CancellationToken.None);
        var started = new List<string>();

        tabs.ScanAllLocal([Vol(@"C:\"), Vol(@"D:\"), Vol(@"E:\")], _ => new TreeViewModel(), (_, root) => started.Add(root.Path));

        CollectionAssert.AreEqual(new[] { @"E:\" }, started);
        Assert.HasCount(3, tabs.Tabs);
    }

    [TestMethod]
    public void given_an_idle_tab_when_scan_all_local_then_the_tab_is_switched_to_a_new_view_and_scanned()
    {
        var tabs = new VolumeTabsViewModel();
        var c = Open(tabs, RootOn(@"C:\", "C"));
        var oldView = c.View;
        var started = new List<string>();

        tabs.ScanAllLocal([Vol(@"C:\")], _ => new TreeViewModel(), (tab, root) => started.Add(root.Path));

        CollectionAssert.AreEqual(new[] { @"C:\" }, started);
        Assert.HasCount(1, tabs.Tabs);
        Assert.AreNotSame(oldView, c.View);
    }
}
