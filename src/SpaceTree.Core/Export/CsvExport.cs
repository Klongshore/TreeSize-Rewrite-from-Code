using System.Globalization;

namespace SpaceTree.Core.Export;

/// <summary>Writes the three kinds of CSV export.</summary>
public static class CsvExport
{
    /// <summary>Rows between progress reports and cancellation checks.</summary>
    public const int BatchSize = 10_000;

    public const string TreeHeader = "Path,Name,Type,SizeOnDisk,LogicalSize,Files,Folders,LastModifiedUtc,Flags";
    public const string LargestFilesHeader = "Rank,Path,SizeOnDisk,LogicalSize,LastModifiedUtc";
    public const string FileTypesHeader = "FileType,Files,SizeOnDisk,PercentOfScanRoot";

    public static Task WriteTreeAsync(TreeExportSnapshot snapshot, TextWriter writer, IProgress<long>? progress, CancellationToken ct) =>
        WriteAsync(TreeHeader, snapshot.Rows, TreeLine, writer, progress, ct);

    public static Task WriteLargestFilesAsync(IReadOnlyList<LargestFileExportRow> rows, TextWriter writer, IProgress<long>? progress, CancellationToken ct) =>
        WriteAsync(LargestFilesHeader, rows, LargestFileLine, writer, progress, ct);

    public static Task WriteFileTypesAsync(IReadOnlyList<FileTypeExportRow> rows, TextWriter writer, IProgress<long>? progress, CancellationToken ct) =>
        WriteAsync(FileTypesHeader, rows, FileTypeLine, writer, progress, ct);

    private static async Task WriteAsync<T>(
        string header, IReadOnlyList<T> rows, Func<T, string> line, TextWriter writer, IProgress<long>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ct.ThrowIfCancellationRequested();
        await writer.WriteAsync(header + Csv.LineEnd).ConfigureAwait(false);
        for (var i = 0; i < rows.Count; i++)
        {
            await writer.WriteAsync(line(rows[i]) + Csv.LineEnd).ConfigureAwait(false);
            if ((i + 1) % BatchSize == 0)
            {
                progress?.Report(i + 1);
                ct.ThrowIfCancellationRequested();
            }
        }

        progress?.Report(rows.Count);
        await writer.FlushAsync(ct).ConfigureAwait(false);
    }

    private static string TreeLine(TreeExportRow r) => Csv.Line(
    [
        Csv.Field(r.Path),
        Csv.Field(r.Name),
        r.IsFolder ? "Folder" : "File",
        Number(r.SizeOnDisk),
        Number(r.LogicalSize),
        r.IsFolder ? Number(r.Files) : "",
        r.IsFolder ? Number(r.Folders) : "",
        Date(r.LastModifiedUtc),
        Csv.Field(r.Flags),
    ]);

    private static string LargestFileLine(LargestFileExportRow r) => Csv.Line(
    [
        Number(r.Rank),
        Csv.Field(r.Path),
        Number(r.SizeOnDisk),
        Number(r.LogicalSize),
        Date(r.LastModifiedUtc),
    ]);

    private static string FileTypeLine(FileTypeExportRow r) => Csv.Line(
    [
        Csv.Field(r.FileType),
        Number(r.Files),
        Number(r.SizeOnDisk),
        r.PercentOfScanRoot.ToString("F1", CultureInfo.InvariantCulture),
    ]);

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Date(DateTime utc) =>
        utc == DateTime.MinValue ? "" : utc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
}
