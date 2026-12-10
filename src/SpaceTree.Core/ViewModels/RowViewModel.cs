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

    public string SizeOnDiskText => SizeFormatter.Format(Item.SizeOnDisk);

    /// <summary>Tells bindings that the Item's totals or children changed while a Scan fills the tree.</summary>
    internal void NotifyItemChanged()
    {
        OnPropertyChanged(nameof(SizeOnDisk));
        OnPropertyChanged(nameof(SizeOnDiskText));
        OnPropertyChanged(nameof(HasChildren));
    }
}
