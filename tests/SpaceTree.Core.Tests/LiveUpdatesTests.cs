using Microsoft.Extensions.Time.Testing;

namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class LiveUpdatesTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    private FakeTimeProvider _time = null!;
    private int _calls;
    private Func<Task> _run = null!;
    private List<AppSettings> _saved = null!;

    [TestInitialize]
    public void SetUp()
    {
        _time = new FakeTimeProvider();
        _calls = 0;
        _saved = [];
        _run = () => { _calls++; return Task.CompletedTask; };
    }

    private LiveUpdates Create(AppSettings? settings = null) =>
        new(_time, () => _run(), Interval, settings ?? new AppSettings(), s => _saved.Add(s));

    private LiveUpdates Ticking()
    {
        var live = Create();
        live.IsAvailable = true;
        live.IsEnabled = true;
        live.IsWindowActive = true;
        return live;
    }

    [TestMethod]
    public void given_everything_on_when_interval_passes_then_catch_up_runs_each_interval()
    {
        var live = Ticking();

        _time.Advance(Interval);
        _time.Advance(Interval);

        Assert.IsTrue(live.IsTicking);
        Assert.AreEqual(2, _calls);
    }

    [TestMethod]
    public void given_not_enabled_when_time_passes_then_nothing_runs()
    {
        var live = Create();
        live.IsAvailable = true;
        live.IsWindowActive = true;

        _time.Advance(TimeSpan.FromSeconds(10));

        Assert.IsFalse(live.IsTicking);
        Assert.AreEqual(0, _calls);
    }

    [TestMethod]
    public void given_not_available_when_time_passes_then_nothing_runs()
    {
        var live = Create(new AppSettings { LiveUpdates = true });
        live.IsWindowActive = true;

        _time.Advance(TimeSpan.FromSeconds(10));

        Assert.AreEqual(0, _calls);
    }

    [TestMethod]
    public void given_window_inactive_when_time_passes_then_nothing_runs()
    {
        var live = Ticking();
        live.IsWindowActive = false;

        _time.Advance(TimeSpan.FromSeconds(10));

        Assert.IsFalse(live.IsTicking);
        Assert.AreEqual(0, _calls);
    }

    [TestMethod]
    public void given_suspended_when_time_passes_then_nothing_runs_until_resumed()
    {
        var live = Ticking();
        live.IsSuspended = true;

        _time.Advance(TimeSpan.FromSeconds(10));
        Assert.AreEqual(0, _calls);

        live.IsSuspended = false;
        _time.Advance(Interval);
        Assert.AreEqual(1, _calls);
    }

    [TestMethod]
    public void given_ticking_when_a_condition_turns_off_then_it_stops_at_once()
    {
        var live = Ticking();
        _time.Advance(Interval);

        live.IsAvailable = false;
        _time.Advance(TimeSpan.FromSeconds(10));

        Assert.AreEqual(1, _calls);
    }

    [TestMethod]
    public void given_previous_catch_up_still_running_when_tick_fires_then_it_is_skipped_not_queued()
    {
        var release = new TaskCompletionSource();
        _run = () => { _calls++; return release.Task; };
        _ = Ticking();

        _time.Advance(Interval);
        _time.Advance(Interval);
        _time.Advance(Interval);
        Assert.AreEqual(1, _calls);

        release.SetResult();
        _time.Advance(Interval);
        Assert.AreEqual(2, _calls);
    }

    [TestMethod]
    public void given_catch_up_throws_when_ticking_then_failures_are_counted_and_ticking_continues()
    {
        _run = () => { _calls++; throw new IOException("boom"); };
        var live = Ticking();

        _time.Advance(Interval);
        _time.Advance(Interval);

        Assert.AreEqual(2, _calls);
        Assert.AreEqual(2, live.FailureCount);
        Assert.IsTrue(live.IsTicking);
    }

    [TestMethod]
    public async Task given_catch_up_task_faults_when_ticking_then_failure_is_counted()
    {
        _run = async () => { _calls++; await Task.Yield(); throw new IOException("boom"); };
        var live = Ticking();

        _time.Advance(Interval);
        for (var i = 0; i < 100 && live.FailureCount == 0; i++)
        {
            await Task.Delay(10);
        }

        Assert.AreEqual(1, live.FailureCount);
    }

    [TestMethod]
    public void given_ticking_when_property_changes_then_is_ticking_is_announced()
    {
        var live = Create();
        var changed = new List<string?>();
        live.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        live.IsAvailable = true;
        live.IsEnabled = true;

        live.IsWindowActive = true;

        CollectionAssert.Contains(changed, nameof(LiveUpdates.IsTicking));
    }

    [TestMethod]
    public void given_default_settings_when_created_then_it_is_off()
    {
        Assert.IsFalse(Create().IsEnabled);
    }

    [TestMethod]
    public void given_saved_setting_on_when_created_then_it_starts_enabled()
    {
        Assert.IsTrue(Create(new AppSettings { LiveUpdates = true }).IsEnabled);
    }

    [TestMethod]
    public void given_enabled_changes_when_set_then_settings_are_saved_with_other_fields_kept()
    {
        var live = Create(new AppSettings { LargestFilesCount = 500 });

        live.IsEnabled = true;
        live.IsEnabled = true;
        live.IsEnabled = false;

        Assert.HasCount(2, _saved);
        Assert.IsTrue(_saved[0].LiveUpdates);
        Assert.IsFalse(_saved[1].LiveUpdates);
        Assert.AreEqual(500, _saved[0].LargestFilesCount);
    }

    [TestMethod]
    public void given_temp_folder_when_enabled_then_setting_round_trips_through_the_store()
    {
        var folder = Path.Combine(Path.GetTempPath(), "SpaceTreeLiveTests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(folder);
            var live = new LiveUpdates(_time, () => Task.CompletedTask, Interval, store.Load(), store.Save);

            live.IsEnabled = true;

            Assert.IsTrue(store.Load().LiveUpdates);
            Assert.IsTrue(new LiveUpdates(_time, () => Task.CompletedTask, Interval, store.Load(), store.Save).IsEnabled);
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
