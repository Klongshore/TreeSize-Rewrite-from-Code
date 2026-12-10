using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SpaceTree.Core.ViewModels;

/// <summary>One visible row of the flattened tree.</summary>
public sealed class RowViewModel : ObservableObject
{
    private bool _isExpanded;
    private bool _isRefreshing;
    private string? _matchCountText;

    internal RowViewModel(Item item, int level)
    {
        Item = item;
        Level = level;
    }

    public Item Item { get; }

    public string Name => Item.Name;

    /// <summary>Indent depth; 0 for the Scan Root.</summary>
    public int Level { get; }

    /// <summary>Changed through <see cref="TreeViewModel.Expand"/> and <see cref="TreeViewModel.Collapse"/>.</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        internal set => SetProperty(ref _isExpanded, value);
    }

    /// <summary>True while a Refresh of this folder runs, for a spinner.</summary>
    public bool IsRefreshing
    {
        get => _isRefreshing;
        internal set => SetProperty(ref _isRefreshing, value);
    }

    /// <summary>"(3 matches)" or "(1 match)" for a folder while a Filter finds too many matches to expand; otherwise null.</summary>
    public string? MatchCountText
    {
        get => _matchCountText;
        internal set => SetProperty(ref _matchCountText, value);
    }

    public bool HasChildren => Item.Children is { Count: > 0 };

    public long SizeOnDisk => Item.SizeOnDisk;

    public string SizeOnDiskText => FormatSize(Item.SizeOnDisk);

    public long LogicalSize => Item.LogicalSize;

    public string LogicalSizeText => FormatSize(Item.LogicalSize);

    /// <summary>Size on Disk as a percentage of the parent's, 0–100, for the bar.</summary>
    public double PercentOfParent => Item.PercentOfParent;

    /// <summary>"42.1 %": one decimal, current culture; "?" for an Unreadable Item, whose size is unknown.</summary>
    public string PercentOfParentText =>
        IsUnreadable ? "?" : Item.PercentOfParent.ToString("F1", CultureInfo.CurrentCulture) + " %";

    public long Files => Item.Files;

    /// <summary>Files below a folder; blank for a file.</summary>
    public string FilesText => FormatCount(Item.Files);

    public long Folders => Item.Folders;

    /// <summary>Folders below a folder, not counting itself; blank for a file.</summary>
    public string FoldersText => FormatCount(Item.Folders);

    /// <summary>The newest last write time of the Item and anything inside it, in local time.</summary>
    public DateTime LastModified => Item.LastModifiedUtc.ToLocalTime();

    /// <summary>Local date and time in the current culture's short format; blank when the scanner couldn't read a date.</summary>
    public string LastModifiedText => FormatLastModified(Item);

    /// <summary>Local date and time in the current culture's short format; blank when the scanner couldn't read a date.</summary>
    internal static string FormatLastModified(Item item) =>
        item.LastModifiedUtc == DateTime.MinValue ? "" : item.LastModifiedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

    /// <summary>A folder that couldn't be read: its size is unknown.</summary>
    public bool IsUnreadable => Item.Flags.HasFlag(ItemFlags.Unreadable);

    /// <summary>A junction or symbolic link: shown, never followed.</summary>
    public bool IsLink => Item.Flags.HasFlag(ItemFlags.Link);

    public bool IsCloudOnly => Item.Flags.HasFlag(ItemFlags.CloudOnly);

    /// <summary>The totals are "at least" values because an Unreadable Folder is at or below this Item.</summary>
    public bool IsLowerBound => Item.IsLowerBound;

    /// <summary>For a hard link counted elsewhere, the full path of the link that carries the size; otherwise null.</summary>
    public string? HardLinkCountedUnder => Item.HardLinkCarrier?.FullPath;

    /// <summary>"Hard link: counted under &lt;path&gt;" for a hard link counted elsewhere; otherwise null (no tooltip).</summary>
    public string? HardLinkToolTip => HardLinkCountedUnder is { } carrier ? "Hard link: counted under " + carrier : null;

    /// <summary>Formats one of this Item's sizes: "?" for an Unreadable Item, "≥ " in front of a lower bound.</summary>
    private string FormatSize(long bytes) =>
        IsUnreadable ? "?"
        : IsLowerBound ? "≥ " + SizeFormatter.Format(bytes)
        : SizeFormatter.Format(bytes);

    /// <summary>Formats one of this folder's counts like its sizes; blank for a file or a Link, which have nothing below.</summary>
    private string FormatCount(long count) =>
        Item.Children is null ? ""
        : IsUnreadable ? "?"
        : IsLowerBound ? "≥ " + count.ToString("N0", CultureInfo.CurrentCulture)
        : count.ToString("N0", CultureInfo.CurrentCulture);

    /// <summary>
    /// Tells bindings that the Item's totals, counts, newest date, children, lower bound or hard-link carrier
    /// changed while a Scan fills the tree.
    /// </summary>
    internal void NotifyItemChanged()
    {
        OnPropertyChanged(nameof(SizeOnDisk));
        OnPropertyChanged(nameof(SizeOnDiskText));
        OnPropertyChanged(nameof(LogicalSize));
        OnPropertyChanged(nameof(LogicalSizeText));
        OnPropertyChanged(nameof(Files));
        OnPropertyChanged(nameof(FilesText));
        OnPropertyChanged(nameof(Folders));
        OnPropertyChanged(nameof(FoldersText));
        OnPropertyChanged(nameof(LastModified));
        OnPropertyChanged(nameof(LastModifiedText));
        NotifyPercentOfParentChanged();
        OnPropertyChanged(nameof(HasChildren));
        OnPropertyChanged(nameof(IsLowerBound));
        OnPropertyChanged(nameof(HardLinkCountedUnder));
        OnPropertyChanged(nameof(HardLinkToolTip));
    }

    /// <summary>Tells bindings that the share of the parent changed: the Item's size or its parent's did.</summary>
    internal void NotifyPercentOfParentChanged()
    {
        OnPropertyChanged(nameof(PercentOfParent));
        OnPropertyChanged(nameof(PercentOfParentText));
    }
}
