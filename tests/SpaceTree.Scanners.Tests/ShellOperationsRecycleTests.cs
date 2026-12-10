using SpaceTree.Core;

namespace SpaceTree.Scanners.Tests;

/// <summary>
/// Recycles for real on the test NTFS Volume. <c>IFileOperation</c> needs an STA thread, so these use
/// <see cref="STATestMethodAttribute"/>; #23 (Permanent Delete) adds its cases the same way.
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
}
