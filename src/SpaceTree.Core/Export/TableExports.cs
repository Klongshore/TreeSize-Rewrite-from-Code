using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Export;

/// <summary>One line of a Largest Files export.</summary>
public readonly record struct LargestFileExportRow(int Rank, string Path, long SizeOnDisk, long LogicalSize, DateTime LastModifiedUtc);

/// <summary>One line of a File Types export.</summary>
public readonly record struct FileTypeExportRow(string FileType, long Files, long SizeOnDisk, double PercentOfScanRoot);

/// <summary>Copies of the two tabs' rows for export; take them on the UI thread, since building a path reads the tree.</summary>
public static class TableExports
{
    public static List<LargestFileExportRow> Snapshot(IEnumerable<LargestFileRow> rows) =>
        rows.Select(r => new LargestFileExportRow(r.Rank, r.Item.FullPath, r.Item.SizeOnDisk, r.Item.LogicalSize, r.Item.LastModifiedUtc)).ToList();

    public static List<FileTypeExportRow> Snapshot(IEnumerable<FileTypeRow> rows) =>
        rows.Select(r => new FileTypeExportRow(r.Key, r.Files, r.SizeOnDisk, r.PercentOfScanRoot)).ToList();
}
