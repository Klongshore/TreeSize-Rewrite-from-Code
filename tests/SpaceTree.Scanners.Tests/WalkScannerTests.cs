using System.Security.AccessControl;
using System.Security.Principal;
using Moq;
using SpaceTree.Core;

namespace SpaceTree.Scanners.Tests;

[TestClass]
public sealed class WalkScannerTests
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
    public async Task given_a_junction_to_a_folder_when_walk_scanned_then_it_is_reported_but_not_entered()
    {
        CreateFile(@"Target\data.bin", 100);
        var junction = Path.Combine(_scanRootPath, "Junction");
        using (var mklink = System.Diagnostics.Process.Start(
                   new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{Path.Combine(_scanRootPath, "Target")}\"")
                   {
                       UseShellExecute = false,
                       CreateNoWindow = true,
                   })!)
        {
            await mklink.WaitForExitAsync();
            Assert.AreEqual(0, mklink.ExitCode, "mklink /J failed");
        }

        try
        {
            var (_, records) = await ScanAsync(CancellationToken.None);

            CollectionAssert.AreEquivalent(
                new[] { "|Folder|0", "Target|Folder|0", @"Target\data.bin|None|100", "Junction|Folder|0" },
                Describe(records));
        }
        finally
        {
            // Remove the junction itself first; a recursive delete can fail on it.
            Directory.Delete(junction);
        }
    }

    [TestMethod]
    public async Task given_a_cancelled_token_when_walk_scanned_then_the_scan_is_not_completed()
    {
        CreateFile("file.txt", 1);

        var (outcome, _) = await ScanAsync(new CancellationToken(canceled: true));

        Assert.AreEqual(new ScanOutcome(ScanKind.Walk, Completed: false, Journal: null), outcome);
    }

    private void CreateFile(string relativePath, int length)
    {
        var path = Path.Combine(_scanRootPath, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[length]);
    }

    private async Task<(ScanOutcome Outcome, List<ItemRecord> Records)> ScanAsync(CancellationToken ct)
    {
        var records = new List<ItemRecord>();
        var sink = new Mock<IItemSink>();
        sink.Setup(s => s.Add(in It.Ref<ItemRecord>.IsAny))
            .Callback(new AddCallback((in ItemRecord record) => records.Add(record)));
        var volume = new VolumeInfo(Path.GetPathRoot(_scanRootPath)!, "", "", VolumeKind.Fixed, 0, 0, "");

        var outcome = await new WalkScanner().ScanAsync(new ScanRoot(_scanRootPath, volume), sink.Object, progress: null, ct);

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
