namespace SpaceTree.Core;

/// <summary>
/// Decides when a Catch-up may start: never while another one runs, and a Catch-up triggered by the window regaining focus
/// at most once every <see cref="FocusInterval"/>. Use from the UI thread.
/// </summary>
public sealed class CatchUpGate(TimeProvider time)
{
    /// <summary>The least time between two Catch-ups triggered by window focus.</summary>
    public static readonly TimeSpan FocusInterval = TimeSpan.FromSeconds(5);

    private readonly TimeProvider _time = time ?? throw new ArgumentNullException(nameof(time));
    private long? _lastStart;

    /// <summary>True while a Catch-up that <see cref="TryBegin"/> allowed hasn't <see cref="End"/>ed.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>Asks to start a Catch-up; when true, call <see cref="End"/> when it is over.</summary>
    /// <param name="throttled">True for a focus-triggered one, which also has to wait <see cref="FocusInterval"/> since the last start.</param>
    public bool TryBegin(bool throttled)
    {
        var now = _time.GetTimestamp();
        if (IsRunning || (throttled && _lastStart is { } last && _time.GetElapsedTime(last, now) < FocusInterval))
        {
            return false;
        }

        IsRunning = true;
        _lastStart = now;
        return true;
    }

    public void End() => IsRunning = false;
}
