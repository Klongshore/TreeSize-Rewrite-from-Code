using CommunityToolkit.Mvvm.ComponentModel;

namespace SpaceTree.Core.ViewModels;

/// <summary>One visible row of the flattened tree.</summary>
public sealed class RowViewModel : ObservableObject
{
    private bool _isExpanded;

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

    public bool HasChildren => Item.Children is { Count: > 0 };

    public long SizeOnDisk => Item.SizeOnDisk;

    public string SizeOnDiskText => FormatSize(Item.SizeOnDisk);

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

    /// <summary>Tells bindings that the Item's totals, children, lower bound or hard-link carrier changed while a Scan fills the tree.</summary>
    internal void NotifyItemChanged()
    {
        OnPropertyChanged(nameof(SizeOnDisk));
        OnPropertyChanged(nameof(SizeOnDiskText));
        OnPropertyChanged(nameof(HasChildren));
        OnPropertyChanged(nameof(IsLowerBound));
        OnPropertyChanged(nameof(HardLinkCountedUnder));
        OnPropertyChanged(nameof(HardLinkToolTip));
    }
}
