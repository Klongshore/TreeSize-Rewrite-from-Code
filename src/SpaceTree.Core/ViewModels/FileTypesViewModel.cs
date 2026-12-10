using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;

namespace SpaceTree.Core.ViewModels;

/// <summary>One line of the File Types table.</summary>
public sealed class FileTypeRow
{
    internal FileTypeRow(string key, long files, long sizeOnDisk, long rootSizeOnDisk)
    {
        Key = key;
        DisplayName = FileTypes.Display(key);
        Files = files;
        SizeOnDisk = sizeOnDisk;
        SizeOnDiskText = SizeFormatter.Format(sizeOnDisk);
        PercentOfScanRoot = rootSizeOnDisk > 0 ? (double)sizeOnDisk / rootSizeOnDisk * 100 : 0;
        PercentText = PercentOfScanRoot.ToString("F1", CultureInfo.CurrentCulture);
    }

    /// <summary>The lower-case extension without the dot; empty for files without one.</summary>
    public string Key { get; }

    public string DisplayName { get; }

    public long Files { get; }

    public long SizeOnDisk { get; }

    public string SizeOnDiskText { get; }

    public double PercentOfScanRoot { get; }

    public string PercentText { get; }
}

/// <summary>
/// The File Types tab: Size on Disk below the Scan Root grouped by File Type. Files that don't count toward folder totals
/// (Links, hard-link copies) are left out.
/// </summary>
public sealed class FileTypesViewModel : PaneViewModelBase
{
    private string? _lowerBoundNote;

    public FileTypesViewModel(TreeViewModel tree, TimeProvider time)
        : base(tree, time)
    {
        ApplyFilterCommand = new RelayCommand<FileTypeRow>(ApplyFilter, row => row is { Key.Length: > 0 });
    }

    /// <summary>Raised with the pattern (<c>*.mp4</c>) after the tree was filtered, so the App can show it in the Filter box.</summary>
    public event EventHandler<string>? FilterApplied;

    /// <summary>Filters the tree to the row's File Type. Disabled for "(no extension)".</summary>
    public RelayCommand<FileTypeRow> ApplyFilterCommand { get; }

    /// <summary>
    /// Largest first, ties by key. The same collection after every recompute, refilled in place, so the grid keeps the
    /// column sort the user chose.
    /// </summary>
    public ObservableCollection<FileTypeRow> Rows { get; } = [];

    /// <summary>Non-null when the Scan Root is a lower bound because some folders couldn't be read.</summary>
    public string? LowerBoundNote
    {
        get => _lowerBoundNote;
        private set => SetProperty(ref _lowerBoundNote, value);
    }

    /// <summary>One pass over the tree, summing files and Size on Disk per File Type.</summary>
    public override void Recompute()
    {
        IsDirty = false;
        var root = Tree.Tree?.Root;
        var rows = new List<FileTypeRow>();
        if (root is not null)
        {
            var totals = new Dictionary<string, (long Files, long Size)>(StringComparer.OrdinalIgnoreCase);
            var lookup = totals.GetAlternateLookup<ReadOnlySpan<char>>();
            var stack = new Stack<Item>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var item = stack.Pop();
                if (item.Children is { } children)
                {
                    foreach (var child in children)
                    {
                        stack.Push(child);
                    }

                    continue;
                }

                if (item.Flags.HasFlag(ItemFlags.Link) || item.HardLinkCarrier is not null)
                {
                    continue;
                }

                // Looked up by span so that a file allocates nothing; a type's key is made once, when it is first seen.
                var extension = FileTypes.ExtensionOf(item.Name);
                if (lookup.TryGetValue(extension, out var total))
                {
                    lookup[extension] = (total.Files + 1, total.Size + item.SizeOnDisk);
                }
                else
                {
                    totals[extension.ToString().ToLowerInvariant()] = (1, item.SizeOnDisk);
                }
            }

            foreach (var (key, total) in totals.OrderByDescending(t => t.Value.Size).ThenBy(t => t.Key, StringComparer.Ordinal))
            {
                rows.Add(new FileTypeRow(key, total.Files, total.Size, root.SizeOnDisk));
            }
        }

        Rows.Clear();
        foreach (var row in rows)
        {
            Rows.Add(row);
        }

        LowerBoundNote = root is { IsLowerBound: true }
            ? "Some folders couldn't be read, so these totals may be too small."
            : null;
    }

    private void ApplyFilter(FileTypeRow? row)
    {
        if (row is not { Key.Length: > 0 })
        {
            return;
        }

        var pattern = "*." + row.Key;
        Tree.SetFilter(pattern);
        FilterApplied?.Invoke(this, pattern);
    }
}
