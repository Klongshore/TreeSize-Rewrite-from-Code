using System.Globalization;

namespace SpaceTree.Core.ViewModels;

/// <summary>The Filter: showing only the Items whose names match, with the folders above them.</summary>
public sealed partial class TreeViewModel
{
    /// <summary>With at most this many matches the folders above them are expanded; with more they stay collapsed.</summary>
    public const int FilterExpandLimit = 1000;

    /// <summary>How often at most the Filter is re-applied while the tree changes under it.</summary>
    private static readonly TimeSpan FilterReapplyInterval = TimeSpan.FromSeconds(1);

    private FilterMatcher? _filterMatcher;
    private FilterResult? _filterResult;

    /// <summary>The view from before the Filter started, shown again when it is cleared.</summary>
    private ViewPaths? _viewBeforeFilter;

    private bool _showMatchCounts;
    private TreeChangeThrottle _filterThrottle = null!;
    private SynchronizationContext? _uiContext;

    /// <summary>The number of matches up to which the folders above them are expanded; lowered by tests.</summary>
    internal int ExpandLimit { get; set; } = FilterExpandLimit;

    /// <summary>The trimmed pattern being filtered by; empty when there is no Filter.</summary>
    public string FilterPattern => _filterMatcher?.Pattern ?? "";

    public bool IsFiltered => _filterMatcher is not null;

    /// <summary>"N matches, X on disk" (X counts each top-level match once), "No matches", or empty without a Filter.</summary>
    public string FilterSummary =>
        _filterResult is not { } result ? ""
        : result.Matches.Count == 0 ? "No matches"
        : string.Format(
            CultureInfo.CurrentCulture,
            result.Matches.Count == 1 ? "{0:N0} match, {1} on disk" : "{0:N0} matches, {1} on disk",
            result.Matches.Count,
            SizeFormatter.Format(result.TopLevelSizeOnDisk));

    private void InitializeFilter(TimeProvider? time)
    {
        _filterThrottle = new TreeChangeThrottle(time ?? TimeProvider.System, FilterReapplyInterval, PostFilterReapply);
        TreeChanged += (_, _) =>
        {
            if (IsFiltered)
            {
                _filterThrottle.Request();
            }
        };
    }

    private void PostFilterReapply()
    {
        if (_uiContext is { } context && !ReferenceEquals(SynchronizationContext.Current, context))
        {
            context.Post(_ => ReapplyFilter(), null);
        }
        else
        {
            ReapplyFilter();
        }
    }

    /// <summary>
    /// Shows only the Items whose names match <paramref name="pattern"/> (a substring, or with <c>*</c> and <c>?</c> wildcards;
    /// case ignored) and the folders above them. A null or empty pattern clears the Filter and shows the view from before it.
    /// </summary>
    public void SetFilter(string? pattern)
    {
        var matcher = FilterMatcher.Create(pattern);
        if (matcher is null)
        {
            ClearFilter();
            return;
        }

        if (_filterMatcher is { } current && current.Pattern == matcher.Pattern)
        {
            return;
        }

        // The throttle's timer fires on a pool thread: a re-apply is posted back to the UI thread, which is the one that sets the Filter
        // (a view model may well be built on another thread, so its construction says nothing).
        _uiContext ??= SynchronizationContext.Current;
        var starting = !IsFiltered;
        var view = SaveView();
        if (starting)
        {
            // Without a tree yet (a Scan hasn't found its root) there is nothing to restore but the default opening.
            _viewBeforeFilter = Tree is null ? null : view;
        }

        _filterMatcher = matcher;
        if (Tree is not null)
        {
            ApplyFilter(view, keepExpansion: false);
        }

        OnPropertyChanged(nameof(FilterPattern));
        OnPropertyChanged(nameof(IsFiltered));
        OnPropertyChanged(nameof(FilterSummary));
    }

    private void ClearFilter()
    {
        if (!IsFiltered)
        {
            return;
        }

        var saved = _viewBeforeFilter;
        _viewBeforeFilter = null;
        _filterMatcher = null;
        _filterResult = null;
        _showMatchCounts = false;
        if (Tree is { } tree)
        {
            if (saved is not null)
            {
                RestoreView(saved);
            }
            else
            {
                SelectedRow = null;
                SelectedRows.Clear();
                Rows.Clear();
                var root = NewRow(tree.Root, level: 0);
                Rows.Add(root);
                Expand(root);
                root.IsExpanded = true;
            }
        }

        OnPropertyChanged(nameof(FilterPattern));
        OnPropertyChanged(nameof(IsFiltered));
        OnPropertyChanged(nameof(FilterSummary));
    }

    /// <summary>The tree changed under the Filter: finds the matches again, keeping the expanded folders and the selection.</summary>
    private void ReapplyFilter()
    {
        if (!IsFiltered || Tree is null)
        {
            return;
        }

        ApplyFilter(SaveView(), keepExpansion: true);
        OnPropertyChanged(nameof(FilterSummary));
    }

    /// <summary>
    /// Works out the matches and rebuilds <see cref="Rows"/> from the Scan Root in one step. With <paramref name="keepExpansion"/>
    /// the folders expanded in <paramref name="view"/> stay expanded, and only folders that weren't shown before are expanded by
    /// the rules; otherwise every folder with a match below it is expanded, up to <see cref="ExpandLimit"/> matches.
    /// </summary>
    private void ApplyFilter(ViewPaths view, bool keepExpansion)
    {
        var tree = Tree!;
        var previous = _filterResult;
        var result = FilterResult.Compute(tree.Root, _filterMatcher!);
        _filterResult = result;
        var expandByRule = result.Matches.Count <= ExpandLimit;
        _showMatchCounts = !expandByRule;

        HashSet<Item>? kept = null;
        if (keepExpansion)
        {
            kept = [];
            foreach (var path in view.Expanded)
            {
                if (Find(tree.Root, path) is (var item, Whole: true))
                {
                    kept.Add(item);
                }
            }
        }

        bool ShouldExpand(Item folder) =>
            ReferenceEquals(folder, tree.Root)
            || (kept?.Contains(folder) ?? false)
            || (expandByRule
                && result.MatchCounts.GetValueOrDefault(folder) > 0
                && (previous is null || !previous.Visible.Contains(folder) || kept is null));

        var rows = new List<RowViewModel>();
        var stack = new Stack<(Item Item, int Level)>();
        stack.Push((tree.Root, 0));
        while (stack.TryPop(out var frame))
        {
            var row = NewRow(frame.Item, frame.Level);
            rows.Add(row);
            if (frame.Item.Children is not null && ShouldExpand(frame.Item))
            {
                row.IsExpanded = true;
                var children = SortedChildren(frame.Item);
                for (var i = children.Count - 1; i >= 0; i--)
                {
                    stack.Push((children[i], frame.Level + 1));
                }
            }
        }

        SelectedRow = null;
        SelectedRows.Clear();
        FirstVisibleRow = null;
        Rows.Clear();
        Rows.InsertRange(0, rows);
        RestoreSelection(view);
        if (keepExpansion)
        {
            ScrollToPath = view.FirstVisible is not null ? Find(tree.Root, view.FirstVisible).Item.FullPath : null;
        }
    }

    /// <summary>
    /// The tree changed and its rows are about to be rebuilt (<see cref="RestoreView"/>): finds the matches in the new tree first,
    /// so the rows and the summary don't show matches of the old one.
    /// </summary>
    private void RefreshFilterResult()
    {
        if (_filterMatcher is null || Tree is not { } tree)
        {
            return;
        }

        _filterResult = FilterResult.Compute(tree.Root, _filterMatcher);
        _showMatchCounts = _filterResult.Matches.Count > ExpandLimit;
        OnPropertyChanged(nameof(FilterSummary));
    }

    /// <summary>"(N matches)" for a folder with matches below it while the Filter finds too many to expand; otherwise null.</summary>
    private string? MatchCountTextFor(Item item)
    {
        if (!_showMatchCounts || _filterResult is not { } result || !result.MatchCounts.TryGetValue(item, out var count) || count == 0)
        {
            return null;
        }

        return string.Format(CultureInfo.CurrentCulture, count == 1 ? "({0:N0} match)" : "({0:N0} matches)", count);
    }
}
