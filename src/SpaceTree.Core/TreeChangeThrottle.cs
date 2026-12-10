namespace SpaceTree.Core;

/// <summary>
/// Limits how often a view recomputes after <see cref="ViewModels.TreeViewModel.TreeChanged"/>: <see cref="Request"/> runs the
/// action at once when <c>minInterval</c> has passed since the last run, else schedules one run for when the interval ends.
/// Requests that arrive while a run is scheduled are merged into it. A scheduled run happens on a timer thread, so an action
/// that touches UI state must marshal to the UI thread itself, must be safe to run while a request runs it inline, and must not throw.
/// </summary>
public sealed class TreeChangeThrottle : IDisposable
{
    private readonly TimeProvider _time;
    private readonly TimeSpan _minInterval;
    private readonly Action _run;
    private readonly Lock _gate = new();
    private ITimer? _timer;
    private long? _lastRun;
    private bool _scheduled;
    private bool _disposed;

    public TreeChangeThrottle(TimeProvider time, TimeSpan minInterval, Action run)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentOutOfRangeException.ThrowIfLessThan(minInterval, TimeSpan.Zero);
        _time = time;
        _minInterval = minInterval;
        _run = run;
    }

    /// <summary>Asks for a run: now when the interval has passed, else once when it ends (merged with any run already scheduled).</summary>
    public void Request()
    {
        lock (_gate)
        {
            if (_disposed || _scheduled)
            {
                return;
            }

            var now = _time.GetTimestamp();
            if (_lastRun is not { } last || _time.GetElapsedTime(last, now) >= _minInterval)
            {
                _lastRun = now;
            }
            else
            {
                _scheduled = true;
                var wait = _minInterval - _time.GetElapsedTime(last, now);
                _timer ??= _time.CreateTimer(_ => OnTimer(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                _timer.Change(wait, Timeout.InfiniteTimeSpan);
                return;
            }
        }

        _run();
    }

    private void OnTimer()
    {
        lock (_gate)
        {
            if (_disposed || !_scheduled)
            {
                return;
            }

            _scheduled = false;
            _lastRun = _time.GetTimestamp();
        }

        _run();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _timer?.Dispose();
        }
    }
}
