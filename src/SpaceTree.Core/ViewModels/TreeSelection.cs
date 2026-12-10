namespace SpaceTree.Core.ViewModels;

/// <summary>The tree's selection: the selected rows' Items in display order, or the target row's Item when nothing is selected.</summary>
public sealed class TreeSelection : IItemSelection
{
    private readonly TreeViewModel _tree;

    public TreeSelection(TreeViewModel tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        _tree = tree;
    }

    /// <summary>The row the menu was opened on: the one right-clicked, or the selected one when opened from the keyboard.</summary>
    public RowViewModel? Target { get; set; }

    public IReadOnlyList<Item> SelectedItems
    {
        get
        {
            var selected = new HashSet<RowViewModel>(_tree.SelectedRows);
            var items = _tree.Rows.Where(selected.Contains).Select(r => r.Item).ToList();
            if (items.Count == 0 && Target is { } target)
            {
                items.Add(target.Item);
            }

            return items;
        }
    }
}
