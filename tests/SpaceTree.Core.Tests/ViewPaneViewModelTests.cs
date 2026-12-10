using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class ViewPaneViewModelTests
{
    private readonly List<AppSettings> _saved = [];

    private ViewPaneViewModel Create(AppSettings? initial = null) => new(initial ?? new AppSettings(), _saved.Add);

    [TestMethod]
    public void given_no_tabs_when_created_then_pane_is_not_visible()
    {
        var pane = Create();

        Assert.IsTrue(pane.IsOpen);
        Assert.IsFalse(pane.IsVisible);
    }

    [TestMethod]
    public void given_open_pane_when_a_tab_is_added_then_it_becomes_visible()
    {
        var pane = Create();
        var changed = new List<string?>();
        pane.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        pane.AddTab(PaneTab.LargestFiles);

        Assert.IsTrue(pane.IsVisible);
        CollectionAssert.Contains(changed, nameof(ViewPaneViewModel.IsVisible));
    }

    [TestMethod]
    public void given_closed_pane_when_a_tab_is_added_then_it_stays_hidden()
    {
        var pane = Create(new AppSettings { PaneOpen = false });

        pane.AddTab(PaneTab.LargestFiles);

        Assert.IsFalse(pane.IsVisible);
    }

    [TestMethod]
    public void given_a_tab_when_added_twice_then_it_is_listed_once()
    {
        var pane = Create();

        pane.AddTab(PaneTab.FileTypes);
        pane.AddTab(PaneTab.FileTypes);

        CollectionAssert.AreEqual(new[] { PaneTab.FileTypes }, pane.AvailableTabs.ToArray());
    }

    [TestMethod]
    public void given_open_pane_when_closed_then_save_gets_the_new_state_and_other_settings_are_kept()
    {
        var pane = Create(new AppSettings { LiveUpdates = true, LargestFilesCount = 500 });

        pane.IsOpen = false;

        var saved = _saved.Single();
        Assert.IsFalse(saved.PaneOpen);
        Assert.IsTrue(saved.LiveUpdates);
        Assert.AreEqual(500, saved.LargestFilesCount);
    }

    [TestMethod]
    public void given_largest_files_count_when_changed_then_it_is_saved_with_the_other_settings()
    {
        var pane = Create(new AppSettings { LiveUpdates = true });

        pane.LargestFilesCount = 500;

        var saved = _saved.Single();
        Assert.AreEqual(500, saved.LargestFilesCount);
        Assert.IsTrue(saved.LiveUpdates);
    }

    [TestMethod]
    public void given_the_same_value_when_set_then_nothing_is_saved()
    {
        var pane = Create();

        pane.IsOpen = true;
        pane.WidthFraction = 0.35;

        Assert.IsEmpty(_saved);
    }

    [TestMethod]
    public void given_a_width_when_set_then_it_is_clamped_and_saved()
    {
        var pane = Create();

        pane.WidthFraction = 0.95;
        pane.WidthFraction = 0.05;

        Assert.AreEqual(0.2, pane.WidthFraction);
        CollectionAssert.AreEqual(new[] { 0.7, 0.2 }, _saved.Select(s => s.PaneWidthFraction).ToArray());
    }

    [TestMethod]
    public void given_an_out_of_range_initial_width_when_created_then_it_is_clamped()
    {
        Assert.AreEqual(0.7, Create(new AppSettings { PaneWidthFraction = 3 }).WidthFraction);
    }

    [TestMethod]
    public void given_two_tabs_when_another_is_selected_then_save_gets_it()
    {
        var pane = Create();
        pane.AddTab(PaneTab.LargestFiles);
        pane.AddTab(PaneTab.FileTypes);

        pane.SelectedTab = PaneTab.FileTypes;

        Assert.AreEqual(PaneTab.FileTypes, pane.SelectedTab);
        Assert.AreEqual(PaneTab.FileTypes, _saved.Single().PaneTab);
    }

    [TestMethod]
    public void given_remembered_tab_not_available_when_tabs_are_added_then_first_is_shown_and_the_remembered_one_is_not_overwritten()
    {
        var pane = Create(new AppSettings { PaneTab = PaneTab.Treemap });

        pane.AddTab(PaneTab.LargestFiles);
        pane.SelectedTab = pane.SelectedTab; // a TabControl echoing the fallback back

        Assert.AreEqual(PaneTab.LargestFiles, pane.SelectedTab);
        Assert.IsEmpty(_saved);
    }

    [TestMethod]
    public void given_remembered_tab_not_available_when_it_arrives_then_it_is_selected()
    {
        var pane = Create(new AppSettings { PaneTab = PaneTab.Treemap });
        pane.AddTab(PaneTab.LargestFiles);

        pane.AddTab(PaneTab.Treemap);

        Assert.AreEqual(PaneTab.Treemap, pane.SelectedTab);
    }
}
