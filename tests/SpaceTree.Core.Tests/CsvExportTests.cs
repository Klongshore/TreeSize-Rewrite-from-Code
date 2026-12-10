using System.Text;
using SpaceTree.Core.Export;

namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class CsvExportTests
{
    private static readonly DateTime Modified = new(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc);

    [TestMethod]
    [DataRow("plain", "plain")]
    [DataRow("a,b", "\"a,b\"")]
    [DataRow("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [DataRow("a\rb", "\"a\rb\"")]
    [DataRow("a\nb", "\"a\nb\"")]
    [DataRow("", "")]
    public void given_value_when_field_taken_then_it_is_quoted_only_when_needed(string value, string expected)
    {
        Assert.AreEqual(expected, Csv.Field(value));
    }

    [TestMethod]
    public void given_fields_when_line_made_then_they_are_joined_with_commas()
    {
        Assert.AreEqual("a,b,c", Csv.Line(["a", "b", "c"]));
    }

    private static ItemTree SmallTree()
    {
        var b = new ItemTreeBuilder();
        b.Add(new ItemRecord(1, 0, @"C:\", 0, 0, Modified, ItemFlags.Folder, 1));
        b.Add(new ItemRecord(2, 1, "big,dir", 0, 0, Modified, ItemFlags.Folder, 2));
        b.Add(new ItemRecord(3, 2, "né.txt", 500, 400, Modified.AddDays(1), ItemFlags.Compressed | ItemFlags.Sparse | ItemFlags.CloudOnly, 3));
        b.Add(new ItemRecord(4, 1, "locked", 0, 0, Modified, ItemFlags.Folder | ItemFlags.Unreadable, 4));
        b.Add(new ItemRecord(5, 1, "link", 0, 0, Modified, ItemFlags.Link, 5));
        b.Add(new ItemRecord(6, 1, "a.bin", 100, 100, DateTime.MinValue, ItemFlags.None, 6));
        b.Add(new ItemRecord(7, 1, "b.bin", 100, 100, DateTime.MinValue, ItemFlags.None, 6));
        return b.Build();
    }

    private static async Task<string> WriteAsync(Func<TextWriter, Task> write)
    {
        using var stream = new MemoryStream();
        await using (var writer = new StreamWriter(stream, new UTF8Encoding(true), leaveOpen: true))
        {
            await write(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    [TestMethod]
    public async Task given_tree_with_every_flag_when_exported_then_text_is_exact_with_bom_and_crlf()
    {
        var tree = SmallTree();
        var snapshot = TreeExportSnapshot.Create(tree.Root, foldersOnly: false);
        using var stream = new MemoryStream();
        await using (var writer = new StreamWriter(stream, new UTF8Encoding(true), leaveOpen: true))
        {
            await CsvExport.WriteTreeAsync(snapshot, writer, null, CancellationToken.None);
        }

        var bytes = stream.ToArray();
        CollectionAssert.AreEqual(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        var lines = text.Split("\r\n");
        CollectionAssert.AreEqual(
            new[]
            {
                CsvExport.TreeHeader,
                @"C:\,C:\,Folder,600,500,4,2,2026-03-05T05:06:07Z,LowerBound",
                "\"C:\\big,dir\",\"big,dir\",Folder,500,400,1,0,2026-03-05T05:06:07Z,",
                "\"C:\\big,dir\\né.txt\",né.txt,File,500,400,,,2026-03-05T05:06:07Z,CloudOnly;Compressed;Sparse",
                @"C:\a.bin,a.bin,File,100,100,,,,",
                @"C:\b.bin,b.bin,File,100,100,,,,HardLinkCopy",
                @"C:\link,link,File,0,0,,,2026-03-04T05:06:07Z,Link",
                @"C:\locked,locked,Folder,0,0,0,0,2026-03-04T05:06:07Z,Unreadable;LowerBound",
                "",
            },
            lines);
    }

    [TestMethod]
    public void given_folders_only_when_snapshot_taken_then_files_are_skipped_and_parents_come_first_by_size()
    {
        var snapshot = TreeExportSnapshot.Create(SmallTree().Root, foldersOnly: true);

        CollectionAssert.AreEqual(
            new[] { @"C:\", @"C:\big,dir", @"C:\locked" },
            snapshot.Rows.Select(r => r.Path).ToArray());
    }

    [TestMethod]
    public void given_nested_tree_when_snapshot_taken_then_order_is_depth_first_parents_first_children_by_size()
    {
        var b = new ItemTreeBuilder();
        b.Add(new ItemRecord(1, 0, @"D:\", 0, 0, Modified, ItemFlags.Folder, 1));
        b.Add(new ItemRecord(2, 1, "small", 0, 0, Modified, ItemFlags.Folder, 2));
        b.Add(new ItemRecord(3, 2, "s.bin", 10, 10, Modified, ItemFlags.None, 3));
        b.Add(new ItemRecord(4, 1, "large", 0, 0, Modified, ItemFlags.Folder, 4));
        b.Add(new ItemRecord(5, 4, "l.bin", 90, 90, Modified, ItemFlags.None, 5));

        var snapshot = TreeExportSnapshot.Create(b.Build().Root, foldersOnly: false);

        CollectionAssert.AreEqual(
            new[] { @"D:\", @"D:\large", @"D:\large\l.bin", @"D:\small", @"D:\small\s.bin" },
            snapshot.Rows.Select(r => r.Path).ToArray());
    }

    [TestMethod]
    public void given_subfolder_when_snapshot_taken_then_it_starts_at_that_folder_with_its_full_path()
    {
        var folder = SmallTree().Root.Children!.Single(c => c.Name == "big,dir");

        var snapshot = TreeExportSnapshot.Create(folder, foldersOnly: false);

        CollectionAssert.AreEqual(new[] { @"C:\big,dir", @"C:\big,dir\né.txt" }, snapshot.Rows.Select(r => r.Path).ToArray());
    }

    [TestMethod]
    public async Task given_largest_files_when_exported_then_text_is_exact()
    {
        var rows = new[]
        {
            new LargestFileExportRow(1, @"C:\a,b.bin", 4096, 4000, Modified),
            new LargestFileExportRow(2, @"C:\c.bin", 10, 10, DateTime.MinValue),
        };

        var text = await WriteAsync(w => CsvExport.WriteLargestFilesAsync(rows, w, null, CancellationToken.None));

        Assert.AreEqual(
            "Rank,Path,SizeOnDisk,LogicalSize,LastModifiedUtc\r\n" +
            "1,\"C:\\a,b.bin\",4096,4000,2026-03-04T05:06:07Z\r\n" +
            "2,C:\\c.bin,10,10,\r\n",
            text.TrimStart('\uFEFF'));
    }

    [TestMethod]
    public async Task given_file_types_when_exported_then_text_is_exact()
    {
        var rows = new[]
        {
            new FileTypeExportRow("mp4", 3, 750, 75.04),
            new FileTypeExportRow("", 1, 250, 24.96),
        };

        var text = await WriteAsync(w => CsvExport.WriteFileTypesAsync(rows, w, null, CancellationToken.None));

        Assert.AreEqual(
            "FileType,Files,SizeOnDisk,PercentOfScanRoot\r\n" +
            "mp4,3,750,75.0\r\n" +
            ",1,250,25.0\r\n",
            text.TrimStart('\uFEFF'));
    }

    private sealed class CancelOnFirstReport(CancellationTokenSource source) : IProgress<long>
    {
        public List<long> Reports { get; } = [];

        public void Report(long value)
        {
            Reports.Add(value);
            source.Cancel();
        }
    }

    [TestMethod]
    public async Task given_cancel_from_progress_when_writing_then_it_stops_within_one_batch()
    {
        var rows = Enumerable.Range(1, 35_000).Select(i => new FileTypeExportRow("t" + i, i, i, 0)).ToList();
        using var source = new CancellationTokenSource();
        var progress = new CancelOnFirstReport(source);
        using var writer = new StringWriter();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => CsvExport.WriteFileTypesAsync(rows, writer, progress, source.Token));

        CollectionAssert.AreEqual(new long[] { CsvExport.BatchSize }, progress.Reports);
        var lines = writer.ToString().Split("\r\n").Length - 1;
        Assert.AreEqual(CsvExport.BatchSize + 1, lines);
    }

    [TestMethod]
    public void given_volume_label_when_name_made_then_it_uses_app_name_label_and_date()
    {
        var volume = new VolumeInfo(@"C:\", "Data", "NTFS", VolumeKind.Fixed, 0, 0, "k");

        Assert.AreEqual($"{AppInfo.Name}-Data-2026-03-04.csv", ExportFileName.For(volume, new DateTime(2026, 3, 4, 23, 0, 0)));
    }

    [TestMethod]
    public void given_no_label_when_name_made_then_it_uses_the_drive_letter_without_colon()
    {
        var volume = new VolumeInfo(@"D:\", "", "NTFS", VolumeKind.Fixed, 0, 0, "k");

        Assert.AreEqual($"{AppInfo.Name}-D-2026-03-04.csv", ExportFileName.For(volume, new DateTime(2026, 3, 4)));
    }

    [TestMethod]
    public void given_invalid_characters_in_label_when_name_made_then_they_become_underscores()
    {
        var volume = new VolumeInfo(@"C:\", "a/b:c*d?e", "NTFS", VolumeKind.Fixed, 0, 0, "k");

        Assert.AreEqual($"{AppInfo.Name}-a_b_c_d_e-2026-03-04.csv", ExportFileName.For(volume, new DateTime(2026, 3, 4)));
    }
}
