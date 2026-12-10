using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SpaceTree.Core.ViewModels;

/// <summary>One line of the Largest Files list.</summary>
public sealed class LargestFileRow
{
    internal LargestFileRow(Item item, int rank)
    {
        Item = item;
        Rank = rank;
        Name = item.Name;
        Folder = item.Parent?.FullPath ?? "";
        SizeOnDiskText = SizeFormatter.Format(item.SizeOnDisk);
        LogicalSizeText = SizeFormatter.Format(item.LogicalSize);
        LastModifiedText = RowViewModel.FormatLastModified(item);
    }

    public Item Item { get; }

    /// <summary>1 for the largest file.</summary>
    public int Rank { get; }

    public string Name { get; }

    /// <summary>The full path of the folder holding the file.</summary>
    public string Folder { get; }

    public string SizeOnDiskText { get; }

    public string LogicalSizeText { get; }

    public string LastModifiedText { get; }
}

/// <summary>
/// The Largest Files tab: the <see cref="Count"/> largest files below the Scan Root by Size on Disk, whatever folder they are in.
/// Files that don't count toward folder totals (Links, hard-link copies) are left out. It recomputes after
/// <see cref="TreeViewModel.TreeChanged"/> only while <see cref="IsActive"/>, at most once a second.
/// </summary>
public sealed class LargestFilesViewModel : ObservableObject, IItemSelection, IDisposable
{
    public static readonly IReadOnlyList<int> AvailableCounts = [100, 500, 1000];

    private static readonly DropOrder Drop = new();
    private static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(1);

    private readonly TreeViewModel _tree;
    private readonly Action<int> _saveCount;
    private readonly TreeChangeThrottle _throttle;
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private int _count;
    private bool _isActive;
    private bool _disposed;
    private bool _isDirty = true;
    private string? _lowerBoundNote;
    private ObservableCollection<LargestFileRow> _rows = [];

    public LargestFilesViewModel(TreeViewModel tree, TimeProvider time, int count, Action<int> saveCount)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(saveCount);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        _tree = tree;
        _count = count;
        _saveCount = saveCount;
        _throttle = new TreeChangeThrottle(time, MinInterval, RunThrottled);
        _tree.TreeChanged += Tree_TreeChanged;
    }

    /// <summary>The largest files, biggest first, ties by path. A new collection after every recompute.</summary>
    public ObservableCollection<LargestFileRow> Rows
    {
        get => _rows;
        private set => SetProperty(ref _rows, value);
    }

    /// <summary>The rows selected in the list; kept in step by the App.</summary>
    public ObservableCollection<LargestFileRow> SelectedRows { get; } = [];

    /// <summary>How many files are listed: 100, 500 or 1000. Setting it saves it and recomputes (when inactive, the next activation does).</summary>
    public int Count
    {
        get => _count;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            if (value == _count)
            {
                return;
            }

            _count = value;
            OnPropertyChanged();
            _saveCount(value);
            RecomputeIfActive();
        }
    }

    /// <summary>True while the tab is selected and the pane is visible. Becoming active while <see cref="IsDirty"/> recomputes at once.</summary>
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (value == _isActive)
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

    /// <summary>True when the tree changed (or nothing was computed yet) since the rows were last computed.</summary>
    public bool IsDirty
    {
        get => _isDirty;
        private set => SetProperty(ref _isDirty, value);
    }

    /// <summary>Non-null when the Scan Root is a lower bound because some folders couldn't be read.</summary>
    public string? LowerBoundNote
    {
        get => _lowerBoundNote;
        private set => SetProperty(ref _lowerBoundNote, value);
    }

    /// <summary>The selected rows' Items, in the order the list shows them.</summary>
    public IReadOnlyList<Item> SelectedItems
    {
        get
        {
            var selected = new HashSet<LargestFileRow>(SelectedRows);
            return _rows.Where(selected.Contains).Select(r => r.Item).ToList();
        }
    }

    /// <summary>One pass over the tree, keeping the largest <see cref="Count"/> files.</summary>
    public void Recompute()
    {
        IsDirty = false;
        var root = _tree.Tree?.Root;
        var rows = new ObservableCollection<LargestFileRow>();
        if (root is not null)
        {
            var rank = 1;
            foreach (var item in TopFiles(root, _count))
            {
                rows.Add(new LargestFileRow(item, rank++));
            }
        }

        // Replacing the rows makes the list drop its selection, which empties SelectedRows too: carry it over afterwards.
        var keep = new HashSet<Item>(SelectedRows.Select(r => r.Item));
        var still = rows.Where(r => keep.Contains(r.Item)).ToList();
        Rows = rows;
        LowerBoundNote = root is { IsLowerBound: true }
            ? "Some folders couldn't be read, so there may be larger files than these."
            : null;
        SelectedRows.Clear();
        foreach (var row in still)
        {
            SelectedRows.Add(row);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _tree.TreeChanged -= Tree_TreeChanged;
        _throttle.Dispose();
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

    private void RecomputeIfActive()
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

    /// <summary>Smallest size first; for equal sizes the path that sorts last first, so it is the one a full queue drops.</summary>
    private sealed class DropOrder : IComparer<(long Size, string Path)>
    {
        public int Compare((long Size, string Path) x, (long Size, string Path) y)
        {
            var bySize = x.Size.CompareTo(y.Size);
            return bySize != 0 ? bySize : string.Compare(y.Path, x.Path, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static List<Item> TopFiles(Item root, int count)
    {
        var queue = new PriorityQueue<Item, (long Size, string Path)>(Drop);
        var stack = new Stack<Item>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var item = stack.Pop();
            if (item.Children is { } children)
            {
                foreach (var child in children)
                {
                    stack.Push(child);
                }

                continue;
            }

            if (item.Flags.HasFlag(ItemFlags.Link) || item.HardLinkCarrier is not null)
            {
                continue;
            }

            if (queue.Count < count)
            {
                queue.Enqueue(item, (item.SizeOnDisk, item.FullPath));
                continue;
            }

            // Full: a smaller file can't get in, so its path (costly to build) is only needed from the smallest kept size up.
            queue.TryPeek(out _, out var smallestKey);
            if (item.SizeOnDisk < smallestKey.Size)
            {
                continue;
            }

            var key = (item.SizeOnDisk, item.FullPath);
            if (Drop.Compare(key, smallestKey) > 0)
            {
                queue.DequeueEnqueue(item, key);
            }
        }

        var items = new List<Item>(queue.Count);
        var keys = new Dictionary<Item, string>(queue.Count);
        while (queue.TryDequeue(out var item, out var priority))
        {
            items.Add(item);
            keys[item] = priority.Path;
        }

        items.Sort((a, b) =>
        {
            var bySize = b.SizeOnDisk.CompareTo(a.SizeOnDisk);
            return bySize != 0 ? bySize : string.Compare(keys[a], keys[b], StringComparison.OrdinalIgnoreCase);
        });
        return items;
    }
}
