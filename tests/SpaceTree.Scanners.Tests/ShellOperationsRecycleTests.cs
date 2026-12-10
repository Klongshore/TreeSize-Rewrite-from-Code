using SpaceTree.Core;

namespace SpaceTree.Scanners.Tests;

/// <summary>
/// Recycles for real on the test NTFS Volume. <c>IFileOperation</c> needs an STA thread, so these use
/// <see cref="STATestMethodAttribute"/>; the Permanent Delete cases below use it the same way.
/// </summary>
[TestClass]
[TestCategory("NtfsVolume")]
[DoNotParallelize]
public class ShellOperationsRecycleTests
{
    private string _volume = "";
    private string _folder = "";

    [TestInitialize]
    public void Setup()
    {
        _volume = NtfsFixture.VolumeRoot();
        _folder = Path.Combine(_volume, $"recycle-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_folder);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (_volume.Length == 0)
        {
            return;
        }

        try
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, recursive: true);
            }
        }
        finally
        {
            RecycleBin.Empty(_volume);
        }
    }

    [STATestMethod]
    public void given_one_file_when_recycled_then_it_is_Recycled_gone_and_in_the_Recycle_Bin()
    {
        var file = Path.Combine(_folder, "a.txt");
        File.WriteAllText(file, "hello");
        var before = RecycleBin.ItemCount(_volume);

        var results = new ShellOperations().RecycleAsync([file]).GetAwaiter().GetResult();

        Assert.AreEqual(1, results.Count);
        Assert.AreEqual(RecycleOutcome.Recycled, results[0].Outcome);
        Assert.IsFalse(File.Exists(file));
        Assert.AreEqual(before + 1, RecycleBin.ItemCount(_volume));
    }

    [STATestMethod]
    public void given_an_existing_file_and_a_missing_path_when_recycled_then_only_the_missing_one_Failed()
    {
        var existing = Path.Combine(_folder, "b.txt");
        var missing = Path.Combine(_folder, "missing.txt");
        File.WriteAllText(existing, "hello");

        var results = new ShellOperations().RecycleAsync([missing, existing]).GetAwaiter().GetResult();

        Assert.AreEqual(2, results.Count);
        Assert.AreEqual(RecycleOutcome.Failed, results[0].Outcome);
        StringAssert.Contains(results[0].Message, "no longer exists");
        Assert.AreEqual(RecycleOutcome.Recycled, results[1].Outcome);
        Assert.IsFalse(File.Exists(existing));
    }

    [STATestMethod]
    public void given_one_file_when_deleted_permanently_then_it_is_Deleted_gone_and_not_in_the_Recycle_Bin()
    {
        var file = Path.Combine(_folder, "p.txt");
        File.WriteAllText(file, "hello");
        var before = RecycleBin.ItemCount(_volume);

        var results = new ShellOperations().DeletePermanentlyAsync([file]).GetAwaiter().GetResult();

        Assert.AreEqual(1, results.Count);
        Assert.AreEqual(RecycleOutcome.Deleted, results[0].Outcome);
        Assert.IsFalse(File.Exists(file));
        Assert.AreEqual(before, RecycleBin.ItemCount(_volume));
    }

    [STATestMethod]
    public void given_a_junction_when_deleted_permanently_then_the_link_is_gone_and_its_target_and_files_remain()
    {
        var target = Path.Combine(_folder, "target");
        Directory.CreateDirectory(target);
        var inside = Path.Combine(target, "keep.txt");
        File.WriteAllText(inside, "keep me");
        var junction = Path.Combine(_folder, "link");
        var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false })!;
        mklink.WaitForExit();
        Assert.IsTrue(Directory.Exists(junction), "the junction should have been created");

        var results = new ShellOperations().DeletePermanentlyAsync([junction]).GetAwaiter().GetResult();

        Assert.AreEqual(RecycleOutcome.Deleted, results.Single().Outcome);
        Assert.IsFalse(Directory.Exists(junction));
        Assert.IsTrue(Directory.Exists(target));
        Assert.IsTrue(File.Exists(inside));
    }

    [STATestMethod]
    public void given_an_existing_file_and_a_missing_path_when_deleted_permanently_then_only_the_missing_one_Failed()
    {
        var existing = Path.Combine(_folder, "q.txt");
        var missing = Path.Combine(_folder, "missing.txt");
        File.WriteAllText(existing, "hello");

        var results = new ShellOperations().DeletePermanentlyAsync([missing, existing]).GetAwaiter().GetResult();

        Assert.AreEqual(2, results.Count);
        Assert.AreEqual(RecycleOutcome.Failed, results[0].Outcome);
        StringAssert.Contains(results[0].Message, "no longer exists");
        Assert.AreEqual(RecycleOutcome.Deleted, results[1].Outcome);
        Assert.IsFalse(File.Exists(existing));
    }
}
