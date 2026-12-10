using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Moq;
using SpaceTree.Core;

namespace SpaceTree.Scanners.Tests;

[TestClass]
public sealed partial class WalkScannerTests
{
    private delegate void AddCallback(in ItemRecord record);

    private string _scanRootPath = "";

    [TestInitialize]
    public void CreateScanRoot()
    {
        _scanRootPath = Path.Combine(Path.GetTempPath(), "SpaceTree-WalkScan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_scanRootPath);
    }

    [TestCleanup]
    public void DeleteScanRoot()
    {
        if (Directory.Exists(_scanRootPath))
        {
            Directory.Delete(_scanRootPath, recursive: true);
        }
    }

    [TestMethod]
    public async Task given_nested_folders_and_files_when_walk_scanned_then_every_item_is_reported_with_its_logical_size()
    {
        CreateFile("top.bin", 5000);
        CreateFile(@"Photos\a.jpg", 1234);
        CreateFile(@"Photos\2025\b.jpg", 70000);
        CreateFile(@"Photos\2025\empty.txt", 0);
        Directory.CreateDirectory(Path.Combine(_scanRootPath, "Photos", "Empty"));
        CreateFile(@"Docs\notes.txt", 12);

        var (outcome, records) = await ScanAsync(CancellationToken.None);

        Assert.IsTrue(outcome.Completed);
        CollectionAssert.AreEquivalent(
            new[]
            {
                "|Folder|0",
                "top.bin|None|5000",
                "Photos|Folder|0",
                @"Photos\a.jpg|None|1234",
                @"Photos\2025|Folder|0",
                @"Photos\2025\b.jpg|None|70000",
                @"Photos\2025\empty.txt|None|0",
                @"Photos\Empty|Folder|0",
                "Docs|Folder|0",
                @"Docs\notes.txt|None|12",
            },
            Describe(records));
    }

    [TestMethod]
    public async Task given_a_folder_when_walk_scanned_then_scan_root_is_id_1_named_by_its_full_path()
    {
        CreateFile("file.txt", 1);

        var (_, records) = await ScanAsync(CancellationToken.None);

        var root = records.Single(r => r.ParentId == 0);
        Assert.AreEqual((1UL, _scanRootPath), (root.Id, root.Name));
    }

    [TestMethod]
    public async Task given_a_file_when_walk_scanned_then_its_size_on_disk_covers_its_length_and_its_file_id_is_known()
    {
        CreateFile("big.bin", 100_000);

        var (_, records) = await ScanAsync(CancellationToken.None);

        var file = records.Single(r => r.Name == "big.bin");
        Assert.IsTrue(file.SizeOnDisk >= 100_000 && file.FileId != 0, $"SizeOnDisk {file.SizeOnDisk}, FileId {file.FileId}");
    }

    [TestMethod]
    public async Task given_a_folder_denying_list_to_the_current_user_when_walk_scanned_then_it_is_unreadable_and_the_scan_completes()
    {
        CreateFile(@"Locked\secret.bin", 4096);
        CreateFile("visible.bin", 10);
        var locked = new DirectoryInfo(Path.Combine(_scanRootPath, "Locked"));
        var deny = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        var security = locked.GetAccessControl();
        security.AddAccessRule(deny);
        locked.SetAccessControl(security);
        try
        {
            var (outcome, records) = await ScanAsync(CancellationToken.None);

            CollectionAssert.AreEquivalent(
                new[] { "|Folder|0", "Locked|Folder, Unreadable|0", "visible.bin|None|10" },
                Describe(records));
            Assert.IsTrue(outcome.Completed);
        }
        finally
        {
            security = locked.GetAccessControl();
            security.RemoveAccessRule(deny);
            locked.SetAccessControl(security);
        }
    }

    [TestMethod]
    public async Task given_a_junction_to_a_folder_when_walk_scanned_then_it_is_a_link_and_not_entered()
    {
        CreateFile(@"Target\data.bin", 100);
        var junction = Path.Combine(_scanRootPath, "Junction");
        Assert.AreEqual(0, await RunAsync("cmd.exe", $"/c mklink /J \"{junction}\" \"{Path.Combine(_scanRootPath, "Target")}\""), "mklink /J failed");

        try
        {
            var (_, records) = await ScanAsync(CancellationToken.None);

            CollectionAssert.AreEquivalent(
                new[] { "|Folder|0", "Target|Folder|0", @"Target\data.bin|None|100", "Junction|Folder, Link|0" },
                Describe(records));
        }
        finally
        {
            // Remove the junction itself first; a recursive delete can fail on it.
            Directory.Delete(junction);
        }
    }

    [TestMethod]
    public async Task given_a_symbolic_link_to_a_folder_when_walk_scanned_then_it_is_a_link_and_not_entered()
    {
        CreateFile(@"Target\data.bin", 100);
        var link = Path.Combine(_scanRootPath, "SymLink");
        await CreateFolderSymbolicLinkAsync(link, Path.Combine(_scanRootPath, "Target"));

        try
        {
            var (_, records) = await ScanAsync(CancellationToken.None);

            CollectionAssert.AreEquivalent(
                new[] { "|Folder|0", "Target|Folder|0", @"Target\data.bin|None|100", "SymLink|Folder, Link|0" },
                Describe(records));
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    [TestMethod]
    public async Task given_a_symbolic_link_loop_when_walk_scanned_then_the_scan_terminates()
    {
        CreateFile(@"Inner\data.bin", 100);
        var loop = Path.Combine(_scanRootPath, "Inner", "Loop");
        await CreateFolderSymbolicLinkAsync(loop, _scanRootPath);

        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var (outcome, records) = await ScanAsync(cancel.Token);

            Assert.IsTrue(outcome.Completed, "the Scan was still running after 60 s");
            CollectionAssert.AreEquivalent(
                new[] { "|Folder|0", "Inner|Folder|0", @"Inner\data.bin|None|100", @"Inner\Loop|Folder, Link|0" },
                Describe(records));
        }
        finally
        {
            Directory.Delete(loop);
        }
    }

    [TestMethod]
    public async Task given_two_hard_links_to_one_file_when_walk_scanned_then_both_have_the_same_non_zero_file_id()
    {
        CreateFile(@"A\file.bin", 5000);
        Directory.CreateDirectory(Path.Combine(_scanRootPath, "B"));
        Assert.IsTrue(
            CreateHardLink(Path.Combine(_scanRootPath, "B", "link.bin"), Path.Combine(_scanRootPath, "A", "file.bin"), 0),
            $"CreateHardLinkW failed: {Marshal.GetLastPInvokeError()}");

        var (_, records) = await ScanAsync(CancellationToken.None);

        var file = records.Single(r => r.Name == "file.bin");
        var link = records.Single(r => r.Name == "link.bin");
        Assert.AreNotEqual(0UL, file.FileId);
        Assert.AreEqual(file.FileId, link.FileId);
    }

    [TestMethod]
    public async Task given_a_compressed_file_when_walk_scanned_then_its_size_on_disk_is_below_its_logical_size()
    {
        CreateFile("zeros.bin", 1024 * 1024);
        Assert.AreEqual(0, await RunAsync("compact.exe", $"/c \"{Path.Combine(_scanRootPath, "zeros.bin")}\""), "compact /c failed");

        var (_, records) = await ScanAsync(CancellationToken.None);

        var file = records.Single(r => r.Name == "zeros.bin");
        Assert.IsTrue(file.Flags.HasFlag(ItemFlags.Compressed), file.Flags.ToString());
        Assert.IsTrue(file.SizeOnDisk < file.LogicalSize, $"SizeOnDisk {file.SizeOnDisk}, LogicalSize {file.LogicalSize}");
    }

    [TestMethod]
    public async Task given_a_sparse_file_when_walk_scanned_then_its_size_on_disk_is_below_its_logical_size()
    {
        CreateFile("sparse.bin", 1024 * 1024);
        var path = Path.Combine(_scanRootPath, "sparse.bin");
        if (await RunAsync("fsutil.exe", $"sparse setflag \"{path}\"") != 0
            || await RunAsync("fsutil.exe", $"sparse setrange \"{path}\" 0 {1024 * 1024}") != 0)
        {
            Assert.Inconclusive("fsutil sparse failed; it may need administrator rights.");
        }

        var (_, records) = await ScanAsync(CancellationToken.None);

        var file = records.Single(r => r.Name == "sparse.bin");
        Assert.IsTrue(file.Flags.HasFlag(ItemFlags.Sparse), file.Flags.ToString());
        Assert.IsTrue(file.SizeOnDisk < file.LogicalSize, $"SizeOnDisk {file.SizeOnDisk}, LogicalSize {file.LogicalSize}");
    }

    [TestMethod]
    public async Task given_a_cancelled_token_when_walk_scanned_then_the_scan_is_not_completed()
    {
        CreateFile("file.txt", 1);

        var (outcome, _) = await ScanAsync(new CancellationToken(canceled: true));

        Assert.AreEqual(new ScanOutcome(ScanKind.Walk, Completed: false, Journal: null), outcome);
    }

    [TestMethod]
    public async Task given_many_nested_folders_when_walk_scanned_in_parallel_then_records_match_a_single_threaded_walk()
    {
        CreateWideAndDeepTree();

        // NTFS updates a folder's entry in its parent's listing lazily; the first walk that opens each folder settles them.
        await ScanAsync(CancellationToken.None, new WalkScanner(workerCount: 1));

        var (parallelOutcome, parallel) = await ScanAsync(CancellationToken.None, new WalkScanner());
        var (singleOutcome, single) = await ScanAsync(CancellationToken.None, new WalkScanner(workerCount: 1));

        Assert.IsTrue(parallelOutcome.Completed && singleOutcome.Completed);
        CollectionAssert.AreEquivalent(DescribeFully(single), DescribeFully(parallel));
        Assert.AreEqual(parallel.Count, parallel.Select(r => r.Id).Distinct().Count(), "Ids must be unique");
    }

    [TestMethod]
    public async Task given_a_scan_when_walk_scanned_in_parallel_then_every_parent_is_reported_before_its_children()
    {
        CreateWideAndDeepTree();

        var (_, records) = await ScanAsync(CancellationToken.None, new WalkScanner());

        var seen = new HashSet<ulong> { 0 };
        foreach (var record in records)
        {
            Assert.IsTrue(seen.Contains(record.ParentId), $"{record.Name} arrived before its parent");
            seen.Add(record.Id);
        }
    }

    [TestMethod]
    public async Task given_a_scan_cancelled_part_way_when_walk_scanned_then_it_stops_early_and_is_not_completed()
    {
        CreateWideAndDeepTree();
        var (_, all) = await ScanAsync(CancellationToken.None, new WalkScanner());
        using var cancellation = new CancellationTokenSource();
        var records = new List<ItemRecord>();
        var sink = new Mock<IItemSink>();
        sink.Setup(s => s.Add(in It.Ref<ItemRecord>.IsAny))
            .Callback(new AddCallback((in ItemRecord record) =>
            {
                lock (records)
                {
                    records.Add(record);
                    if (records.Count == 20)
                    {
                        cancellation.Cancel();
                    }
                }
            }));

        var outcome = await new WalkScanner().ScanAsync(new ScanRoot(_scanRootPath, Volume()), sink.Object, progress: null, cancellation.Token);

        Assert.IsFalse(outcome.Completed);
        Assert.IsLessThan(all.Count, records.Count);
    }

    [TestMethod]
    public async Task given_a_scan_when_it_completes_then_the_last_progress_report_counts_every_item()
    {
        CreateWideAndDeepTree();
        var reports = new List<ScanProgress>();
        var progress = new Mock<IProgress<ScanProgress>>();
        progress.Setup(p => p.Report(It.IsAny<ScanProgress>())).Callback((ScanProgress p) =>
        {
            lock (reports)
            {
                reports.Add(p);
            }
        });

        var (_, records) = await ScanAsync(CancellationToken.None, new WalkScanner(), progress.Object);

        Assert.AreEqual(records.Count, reports[^1].ItemsFound);
    }

    /// <summary>26 folders over 3 levels with a few files each: enough work to spread across workers.</summary>
    private void CreateWideAndDeepTree()
    {
        for (var a = 0; a < 5; a++)
        {
            for (var b = 0; b < 4; b++)
            {
                CreateFile($@"A{a}\B{b}\C\file{a}{b}.bin", (a * 4) + b);
                CreateFile($@"A{a}\B{b}\x.txt", 3);
            }

            CreateFile($@"A{a}\top.bin", a);
        }
    }

    private VolumeInfo Volume() => new(Path.GetPathRoot(_scanRootPath)!, "", "", VolumeKind.Fixed, 0, 0, "");

    /// <summary>Every field except the Ids, with the parent identified by its relative path.</summary>
    private static string[] DescribeFully(List<ItemRecord> records)
    {
        var byId = records.ToDictionary(r => r.Id);
        return records
            .Select(r => $"{RelativePath(r, byId)}|{r.Flags}|{r.LogicalSize}|{r.SizeOnDisk}|{r.LastModifiedUtc.Ticks}|{r.FileId}")
            .ToArray();
    }

    /// <summary>Creates a folder symbolic link, or marks the test Inconclusive: it needs admin rights or Developer Mode.</summary>
    private static async Task CreateFolderSymbolicLinkAsync(string link, string target)
    {
        if (await RunAsync("cmd.exe", $"/c mklink /D \"{link}\" \"{target}\"") != 0)
        {
            Assert.Inconclusive("mklink /D failed; creating symbolic links needs administrator rights or Developer Mode.");
        }
    }

    private static async Task<int> RunAsync(string fileName, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        await Task.WhenAll(output, error);
        return process.ExitCode;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLink(string fileName, string existingFileName, nint securityAttributes);

    private void CreateFile(string relativePath, int length)
    {
        var path = Path.Combine(_scanRootPath, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[length]);
    }

    private async Task<(ScanOutcome Outcome, List<ItemRecord> Records)> ScanAsync(
        CancellationToken ct, WalkScanner? scanner = null, IProgress<ScanProgress>? progress = null)
    {
        var records = new List<ItemRecord>();
        var sink = new Mock<IItemSink>();
        sink.Setup(s => s.Add(in It.Ref<ItemRecord>.IsAny))
            .Callback(new AddCallback((in ItemRecord record) =>
            {
                // Called from several worker threads at once.
                lock (records)
                {
                    records.Add(record);
                }
            }));

        var outcome = await (scanner ?? new WalkScanner()).ScanAsync(new ScanRoot(_scanRootPath, Volume()), sink.Object, progress, ct);

        return (outcome, records);
    }

    /// <summary>"relative path|flags|LogicalSize" for every record; the Scan Root's relative path is empty.</summary>
    private static string[] Describe(List<ItemRecord> records)
    {
        var byId = records.ToDictionary(r => r.Id);
        return records.Select(r => $"{RelativePath(r, byId)}|{r.Flags}|{r.LogicalSize}").ToArray();
    }

    private static string RelativePath(ItemRecord record, Dictionary<ulong, ItemRecord> byId)
    {
        var names = new List<string>();
        for (var r = record; r.ParentId != 0; r = byId[r.ParentId])
        {
            names.Add(r.Name);
        }

        names.Reverse();
        return string.Join('\\', names);
    }
}
