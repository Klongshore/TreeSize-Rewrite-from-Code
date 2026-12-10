namespace SpaceTree.Core.ViewModels;

/// <summary>The tree's own right-click menu: an <see cref="ItemMenuViewModel"/> over the tree's <see cref="TreeSelection"/>.</summary>
public sealed class ContextMenuViewModel(TreeViewModel tree, IClipboard clipboard, RecycleWorkflow? recycle = null, Func<Task>? refreshVolume = null, PermanentDeleteWorkflow? permanentDelete = null, Action<Item>? exportFolder = null)
    : ItemMenuViewModel(new TreeSelection(tree), tree, clipboard, recycle, refreshVolume, isTree: true, permanentDelete, exportFolder);
