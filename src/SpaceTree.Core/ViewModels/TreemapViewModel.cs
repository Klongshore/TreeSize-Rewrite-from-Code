using System.Globalization;
using SpaceTree.Core.Treemap;

namespace SpaceTree.Core.ViewModels;

/// <summary>One line of the Treemap legend: a File Type with its colour and size, or "Other" (null <see cref="Key"/>).</summary>
public sealed record TreemapLegendRow(string? Key, string Display, string ColourHex, string SizeText);

/// <summary>
/// The Treemap tab: the boxes for the Scan Root, laid out in the area the control has, and the legend. It recomputes after
/// <see cref="TreeViewModel.TreeChanged"/> or a resize only while <see cref="PaneViewModelBase.IsActive"/>, at most once a second.
/// </summary>
public sealed class TreemapViewModel : PaneViewModelBase
{
    private static readonly TreemapResult Empty = new([], false);

    private TreemapRect _bounds;
    private TreemapResult _result = Empty;
    private IReadOnlyList<string> _topTypes = [];
    private IReadOnlyList<TreemapLegendRow> _legend = [];
    private long _rootSize;

    public TreemapViewModel(TreeViewModel tree, TimeProvider time)
        : base(tree, time)
    {
    }

    public TreemapResult Result
    {
        get => _result;
        private set => SetProperty(ref _result, value);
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
        var root = Tree.Tree?.Root;
        if (root is null)
        {
            _rootSize = 0;
            Result = Empty;
            TopTypes = [];
            Legend = [];
            return;
        }

        _rootSize = root.SizeOnDisk;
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

    /// <summary>The path, then the Size on Disk with its share of the Scan Root.</summary>
    public string TooltipFor(TreemapBox box)
    {
        ArgumentNullException.ThrowIfNull(box);
        var size = box.Item.CountedSizeOnDisk;
        var percent = _rootSize > 0 ? (double)size / _rootSize * 100 : 0;
        return $"{box.Item.FullPath}\nSize on Disk: {SizeFormatter.Format(size)} ({percent.ToString("F1", CultureInfo.CurrentCulture)}% of Scan Root)";
    }
}
