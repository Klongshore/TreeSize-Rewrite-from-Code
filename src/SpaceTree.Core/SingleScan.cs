namespace SpaceTree.Core;

/// <summary>Keeps at most one Scan running: starting a new Scan cancels the one before it. Use from one thread.</summary>
public sealed class SingleScan
{
    private CancellationTokenSource? _current;

    /// <summary>Cancels the running Scan, if any, and returns the token for the new one.</summary>
    public CancellationToken Start()
    {
        Cancel();
        _current = new CancellationTokenSource();
        return _current.Token;
    }

    /// <summary>Cancels the running Scan, if any.</summary>
    public void Cancel()
    {
        // Not disposed: the cancelled Scan may still be observing its token, and a source without a timer holds nothing native.
        _current?.Cancel();
        _current = null;
    }
}
