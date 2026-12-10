using CommunityToolkit.Mvvm.ComponentModel;

namespace SpaceTree.Core;

/// <summary>
/// Live Updates: repeats a Catch-up every <c>interval</c> while it is available (an NTFS Volume, as administrator), switched
/// on, the window is active and nothing suspends it (a menu or dialog is open). A tick never starts while the previous
/// Catch-up is still running. Change the properties from the UI thread; <c>runCatchUp</c> is called from the timer's thread.
/// </summary>
public sealed class LiveUpdates : ObservableObject, IDisposable
{
    private readonly TimeProvider _time;
    private readonly Func<Task> _runCatchUp;
    private readonly TimeSpan _interval;
    private readonly Action<AppSettings> _save;
    private AppSettings _settings;
    private ITimer? _timer;
    private int _running;
    private int _failureCount;
    private bool _isAvailable;
    private bool _isEnabled;
    private bool _isWindowActive;
    private bool _isSuspended;

    /// <param name="time">Makes the periodic timer.</param>
    /// <param name="runCatchUp">Runs one Catch-up; its exceptions are counted in <see cref="FailureCount"/>.</param>
    /// <param name="interval">Time between ticks.</param>
    /// <param name="initial">Settings loaded at start: <see cref="IsEnabled"/> starts from <see cref="AppSettings.LiveUpdates"/>.</param>
    /// <param name="save">Called with the settings whenever <see cref="IsEnabled"/> changes.</param>
    public LiveUpdates(TimeProvider time, Func<Task> runCatchUp, TimeSpan interval, AppSettings initial, Action<AppSettings> save)
    {
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _runCatchUp = runCatchUp ?? throw new ArgumentNullException(nameof(runCatchUp));
        ArgumentNullException.ThrowIfNull(initial);
        _save = save ?? throw new ArgumentNullException(nameof(save));
        _interval = interval;
        _settings = initial;
        _isEnabled = initial.LiveUpdates;
    }

    /// <summary>True on an NTFS Volume when running as administrator.</summary>
    public bool IsAvailable
    {
        get => _isAvailable;
        set => Set(ref _isAvailable, value);
    }

    /// <summary>The user's choice (View > Live updates); saved in the settings.</summary>
    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (!Set(ref _isEnabled, value))
            {
                return;
            }

            _settings = _settings with { LiveUpdates = value };
            _save(_settings);
        }
    }

    public bool IsWindowActive
    {
        get => _isWindowActive;
        set => Set(ref _isWindowActive, value);
    }

    /// <summary>True while a menu or dialog is open.</summary>
    public bool IsSuspended
    {
        get => _isSuspended;
        set => Set(ref _isSuspended, value);
    }

    /// <summary>Available, enabled, window active and not suspended: Catch-ups are being repeated.</summary>
    public bool IsTicking => IsAvailable && IsEnabled && IsWindowActive && !IsSuspended;

    /// <summary>How many Catch-ups threw.</summary>
    public int FailureCount => Volatile.Read(ref _failureCount);

    public void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private bool Set(ref bool field, bool value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (field == value)
        {
            return false;
        }

        field = value;
        OnPropertyChanged(name);
        OnPropertyChanged(nameof(IsTicking));
        UpdateTimer();
        return true;
    }

    private void UpdateTimer()
    {
        if (IsTicking)
        {
            _timer ??= _time.CreateTimer(_ => Tick(), null, _interval, _interval);
        }
        else
        {
            Dispose();
        }
    }

    private void Tick()
    {
        // Skip, don't queue, while the previous Catch-up is still running.
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
        {
            return;
        }

        _ = RunAsync();
    }

    private async Task RunAsync()
    {
        try
        {
            await _runCatchUp().ConfigureAwait(false);
        }
        catch (Exception)
        {
            Interlocked.Increment(ref _failureCount);
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }
}
