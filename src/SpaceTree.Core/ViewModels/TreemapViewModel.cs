using System.Globalization;
using SpaceTree.Core.Treemap;

namespace SpaceTree.Core.ViewModels;

/// <summary>One line of the Treemap legend: a File Type with its colour and size, or "Other" (null <see cref="Key"/>).</summary>
public sealed record TreemapLegendRow(string? Key, string Display, string ColourHex, string SizeText);

/// <summary>
/// The Treemap tab: the boxes for the Scan Root, laid out in the area the control has, and the legend. It recomputes after
/// <see cref="TreeViewModel.TreeChanged"/> or a resize only while <see cref="PaneViewModelBase.IsActive"/>, at most once a second.
/// </summary>
public sealed class TreemapViewModel : PaneViewModelBase, IItemSelection
{
    private static readonly TreemapResult Empty = new([], false);

    private TreemapRect _bounds;
    private TreemapResult _result = Empty;
    private IReadOnlyList<string> _topTypes = [];
    private IReadOnlyList<TreemapLegendRow> _legend = [];
    private long _rootSize;
    private Item? _zoomRoot;
    private IReadOnlyList<Item> _breadcrumb = [];
    private TreemapBox? _rightClickedBox;

    /// <summary>The names from the Scan Root down to <see cref="ZoomRoot"/>, kept so the zoom can be found again after the Items were replaced.</summary>
    private IReadOnlyList<string> _zoomPath = [];

    private Dictionary<Item, TreemapBox>? _boxesByItem;

    public TreemapViewModel(TreeViewModel tree, TimeProvider time)
        : base(tree, time)
    {
        Tree.PropertyChanged += Tree_PropertyChanged;
    }

    /// <summary>Raised with the pattern (<c>*.mp4</c>) after a legend click filtered the tree, so the App can show it in the Filter box.</summary>
    public event EventHandler<string>? FilterApplied;

    /// <summary>The folder the boxes are laid out from; null means the Scan Root.</summary>
    public Item? ZoomRoot
    {
        get => _zoomRoot;
        private set => SetProperty(ref _zoomRoot, value);
    }

    /// <summary>The Items from the Scan Root down to <see cref="ZoomRoot"/>; empty while there is no tree.</summary>
    public IReadOnlyList<Item> Breadcrumb
    {
        get => _breadcrumb;
        private set => SetProperty(ref _breadcrumb, value);
    }

    /// <summary>The box the right-click menu acts on, set by the App before it opens the menu.</summary>
    public TreemapBox? RightClickedBox
    {
        get => _rightClickedBox;
        set => SetProperty(ref _rightClickedBox, value);
    }

    IReadOnlyList<Item> IItemSelection.SelectedItems => _rightClickedBox is { } box ? [box.Item] : [];

    /// <summary>
    /// The box of the Item selected in the tree, else the box of its nearest ancestor that is drawn; null when nothing is selected
    /// or the Item lies outside <see cref="ZoomRoot"/>.
    /// </summary>
    public TreemapBox? SelectedBox
    {
        get
        {
            if (Tree.SelectedRow?.Item is not { } item || Tree.Tree is not { } tree)
            {
                return null;
            }

            var top = _zoomRoot ?? tree.Root;
            var inside = false;
            for (var up = item; up is not null && !inside; up = up.Parent)
            {
                inside = ReferenceEquals(up, top);
            }

            if (!inside)
            {
                return null;
            }

            var boxes = _boxesByItem ??= BoxesByItem(_result);
            for (var up = item; up is not null; up = up.Parent)
            {
                if (boxes.TryGetValue(up, out var box))
                {
                    return box;
                }
            }

            return null;
        }
    }

    /// <summary>A folder becomes the zoom root; a file makes its parent folder the zoom root.</summary>
    public void ZoomIn(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var folder = item.Children is null ? item.Parent : item;
        if (folder is null)
        {
            return;
        }

        SetZoom(folder);
        Recompute();
    }

    /// <summary>Zooms out (or back to the Scan Root) to <paramref name="crumb"/>, one of <see cref="Breadcrumb"/>.</summary>
    public void ZoomTo(Item crumb)
    {
        ArgumentNullException.ThrowIfNull(crumb);
        SetZoom(crumb);
        Recompute();
    }

    /// <summary>A click on a box selects its Item in the tree, expanding the folders above it.</summary>
    public void Select(TreemapBox box)
    {
        ArgumentNullException.ThrowIfNull(box);
        Tree.Reveal(box.Item);
    }

    /// <summary>A click on a legend colour filters the tree to that File Type. Nothing for "Other" (null) or an empty key.</summary>
    public void LegendClick(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return;
        }

        var pattern = "*." + key;
        Tree.SetFilter(pattern);
        FilterApplied?.Invoke(this, pattern);
    }

    public override void Dispose()
    {
        Tree.PropertyChanged -= Tree_PropertyChanged;
        base.Dispose();
    }

    private void Tree_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TreeViewModel.SelectedRow))
        {
            OnPropertyChanged(nameof(SelectedBox));
        }
    }

    private static Dictionary<Item, TreemapBox> BoxesByItem(TreemapResult result)
    {
        var map = new Dictionary<Item, TreemapBox>(result.Boxes.Count);
        foreach (var box in result.Boxes)
        {
            map[box.Item] = box;
        }

        return map;
    }

    private void SetZoom(Item? folder)
    {
        var root = Tree.Tree?.Root;
        if (root is null || folder is null || ReferenceEquals(folder, root))
        {
            _zoomPath = [];
            ZoomRoot = null;
        }
        else
        {
            var names = new List<string>();
            for (var up = folder; up.Parent is not null; up = up.Parent)
            {
                names.Add(up.Name);
            }

            names.Reverse();
            _zoomPath = names;
            ZoomRoot = folder;
        }

        Breadcrumb = BreadcrumbOf(root, ZoomRoot);
    }

    private static List<Item> BreadcrumbOf(Item? root, Item? zoomRoot)
    {
        var crumbs = new List<Item>();
        if (root is null)
        {
            return crumbs;
        }

        for (var up = zoomRoot; up is not null; up = up.Parent)
        {
            crumbs.Add(up);
        }

        if (zoomRoot is null)
        {
            crumbs.Add(root);
        }

        crumbs.Reverse();
        return crumbs;
    }

    /// <summary>Finds the zoom folder again in the current tree by its path, or its deepest ancestor that still exists; null for the Scan Root.</summary>
    private Item? ResolveZoom(Item root)
    {
        var folder = root;
        foreach (var name in _zoomPath)
        {
            var next = folder.Children?.FirstOrDefault(c => c.Children is not null && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
            if (next is null)
            {
                break;
            }

            folder = next;
        }

        return ReferenceEquals(folder, root) ? null : folder;
    }

    public TreemapResult Result
    {
        get => _result;
        private set
        {
            if (SetProperty(ref _result, value))
            {
                _boxesByItem = null;
                _rightClickedBox = null;
                OnPropertyChanged(nameof(SelectedBox));
            }
        }
    }

    /// <summary>The File Types with their own colour, biggest first.</summary>
    public IReadOnlyList<string> TopTypes
    {
        get => _topTypes;
        private set => SetProperty(ref _topTypes, value);
    }

    /// <summary>The top types with their sizes, then "Other" when anything is left.</summary>
    public IReadOnlyList<TreemapLegendRow> Legend
    {
        get => _legend;
        private set => SetProperty(ref _legend, value);
    }

    /// <summary>The colour (#RRGGBB) a box is filled with.</summary>
    public string ColourOf(TreemapBox box) => TreemapPalette.ColourOf(box.FileTypeKey, TopTypes);

    /// <summary>The area the control has changed: lays out again at once the first time, after that at most once a second.</summary>
    public void Resize(TreemapRect bounds)
    {
        if (bounds == _bounds)
        {
            return;
        }

        var first = _bounds.Width <= 0 || _bounds.Height <= 0;
        _bounds = bounds;
        if (first)
        {
            RecomputeIfActive();
        }
        else
        {
            RequestRecompute();
        }
    }

    public override void Recompute() => Recompute(_bounds);

    /// <summary>Lays the Scan Root out in <paramref name="bounds"/> now.</summary>
    public void Recompute(TreemapRect bounds)
    {
        _bounds = bounds;
        IsDirty = false;
        var scanRoot = Tree.Tree?.Root;
        if (scanRoot is null)
        {
            _rootSize = 0;
            _zoomPath = [];
            ZoomRoot = null;
            Breadcrumb = [];
            Result = Empty;
            TopTypes = [];
            Legend = [];
            return;
        }

        // The zoom folder may be gone (Refresh, Recycle, Catch-up): follow it to its deepest ancestor that is still there.
        if (_zoomRoot is not null)
        {
            SetZoomTo(ResolveZoom(scanRoot));
        }
        else if (Breadcrumb.Count == 0 || !ReferenceEquals(Breadcrumb[0], scanRoot))
        {
            Breadcrumb = BreadcrumbOf(scanRoot, null);
        }

        _rootSize = scanRoot.SizeOnDisk;
        var root = _zoomRoot ?? scanRoot;
        var totals = FileTypeTotals.Sum(root);
        var ranked = FileTypeTotals.Ranked(totals).ToList();
        var top = ranked.Take(TreemapPalette.Colours.Length).ToList();
        var legend = new List<TreemapLegendRow>();
        for (var i = 0; i < top.Count; i++)
        {
            legend.Add(new TreemapLegendRow(top[i].Key, FileTypes.Display(top[i].Key), TreemapPalette.Colours[i], SizeFormatter.Format(top[i].Value.Size)));
        }

        var other = ranked.Skip(top.Count).Sum(t => t.Value.Size);
        if (other > 0)
        {
            legend.Add(new TreemapLegendRow(null, "Other", TreemapPalette.OtherColour, SizeFormatter.Format(other)));
        }

        TopTypes = top.Select(t => t.Key).ToList();
        Legend = legend;
        Result = TreemapLayout.Compute(root, bounds);
    }

    private void SetZoomTo(Item? resolved)
    {
        if (!ReferenceEquals(resolved, _zoomRoot) || Breadcrumb.Count == 0 || !ReferenceEquals(Breadcrumb[^1], resolved ?? Tree.Tree!.Root))
        {
            SetZoom(resolved);
        }
    }

    /// <summary>The path, then the Size on Disk with its share of the Scan Root.</summary>
    public string TooltipFor(TreemapBox box)
    {
        ArgumentNullException.ThrowIfNull(box);
        var size = box.Item.CountedSizeOnDisk;
        var percent = _rootSize > 0 ? (double)size / _rootSize * 100 : 0;
        return $"{box.Item.FullPath}\nSize on Disk: {SizeFormatter.Format(size)} ({percent.ToString("F1", CultureInfo.CurrentCulture)}% of Scan Root)";
    }
}
