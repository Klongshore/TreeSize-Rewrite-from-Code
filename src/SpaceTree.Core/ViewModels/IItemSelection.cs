namespace SpaceTree.Core.ViewModels;

/// <summary>The Items a right-click menu acts on: the selection of whichever list (tree, Largest Files, Treemap) it was opened in.</summary>
public interface IItemSelection
{
    /// <summary>The selected Items, in the order the list shows them.</summary>
    IReadOnlyList<Item> SelectedItems { get; }
}
