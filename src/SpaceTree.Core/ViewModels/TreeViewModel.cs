using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SpaceTree.Core.ViewModels;

/// <summary>The Item tree flattened into the list of currently visible rows, for a virtualised grid.</summary>
public sealed class TreeViewModel : ObservableObject
{
    public TreeViewModel(ItemTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        Tree = tree;
        var root = new RowViewModel(tree.Root, level: 0);
        Rows.Add(root);
        Expand(root);
    }

    public ItemTree Tree { get; }

    /// <summary>Visible rows, in display order.</summary>
    public ObservableCollection<RowViewModel> Rows { get; } = [];

    /// <summary>Inserts the row's sorted children directly below it. Does nothing if it has none or is already expanded.</summary>
    public void Expand(RowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.IsExpanded || !row.HasChildren)
        {
            return;
        }

        var index = IndexOf(row);
        foreach (var child in row.Item.Children!)
        {
            Rows.Insert(++index, new RowViewModel(child, row.Level + 1));
        }

        row.IsExpanded = true;
    }

    /// <summary>Removes every visible descendant of the row, however deep.</summary>
    public void Collapse(RowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.IsExpanded)
        {
            return;
        }

        var index = IndexOf(row);
        var end = index + 1;
        while (end < Rows.Count && Rows[end].Level > row.Level)
        {
            end++;
        }

        // One removal per row: fine for now; a range-capable collection can replace this if large collapses get slow.
        for (var i = end - 1; i > index; i--)
        {
            Rows.RemoveAt(i);
        }

        row.IsExpanded = false;
    }

    private int IndexOf(RowViewModel row)
    {
        var index = Rows.IndexOf(row);
        return index >= 0 ? index : throw new ArgumentException("The row is not visible in this tree.", nameof(row));
    }
}
