using CommunityToolkit.Mvvm.ComponentModel;

namespace SpaceTree.Core.ViewModels;

/// <summary>
/// What the right-hand pane's computed tabs share: they recompute after <see cref="TreeViewModel.TreeChanged"/> only while
/// <see cref="IsActive"/>, at most once a second; while inactive they only become <see cref="IsDirty"/> and catch up on activation.
/// </summary>
public abstract class PaneViewModelBase : ObservableObject, IDisposable
{
    private static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(1);

    private readonly TreeChangeThrottle _throttle;
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private bool _isActive;
    private bool _disposed;
    private bool _isDirty = true;

    protected PaneViewModelBase(TreeViewModel tree, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(time);
        Tree = tree;
        _throttle = new TreeChangeThrottle(time, MinInterval, RunThrottled);
        Tree.TreeChanged += Tree_TreeChanged;
    }

    protected TreeViewModel Tree { get; }

    /// <summary>True while the tab is selected and the pane is visible. Becoming active while <see cref="IsDirty"/> recomputes at once.</summary>
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (value == _isActive || _disposed)
            {
                return;
            }

            _isActive = value;
            OnPropertyChanged();
            if (value && _isDirty)
            {
                Recompute();
            }
        }
    }

    /// <summary>True when the tree changed (or nothing was computed yet) since the result was last computed.</summary>
    public bool IsDirty
    {
        get => _isDirty;
        protected set => SetProperty(ref _isDirty, value);
    }

    /// <summary>Computes the tab's result from the tree now, and clears <see cref="IsDirty"/>.</summary>
    public abstract void Recompute();

    public virtual void Dispose()
    {
        _disposed = true;
        Tree.TreeChanged -= Tree_TreeChanged;
        _throttle.Dispose();
    }

    /// <summary>Asks for a recompute through the same once-a-second throttle as a tree change (a resize, for instance).</summary>
    protected void RequestRecompute() => _throttle.Request();

    /// <summary>Recomputes when active, else marks the result dirty.</summary>
    protected void RecomputeIfActive()
    {
        if (_disposed)
        {
            return;
        }

        if (_isActive)
        {
            Recompute();
        }
        else
        {
            IsDirty = true;
        }
    }

    private void Tree_TreeChanged(object? sender, EventArgs e)
    {
        if (!_isActive)
        {
            IsDirty = true;
            return;
        }

        _throttle.Request();
    }

    /// <summary>Runs inline for a request on the UI thread, or on a timer thread for a delayed one: back to the UI thread for that.</summary>
    private void RunThrottled()
    {
        if (_context is not null && SynchronizationContext.Current != _context)
        {
            _context.Post(_ => RecomputeIfActive(), null);
            return;
        }

        RecomputeIfActive();
    }
}
