using System.Globalization;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

[TestClass]
[DoNotParallelize]
public sealed class RowViewModelTests
{
    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private CultureInfo _originalCulture = CultureInfo.CurrentCulture;

    [TestInitialize]
    public void UseInvariantCulture()
    {
        _originalCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
    }

    [TestCleanup]
    public void RestoreCulture() => CultureInfo.CurrentCulture = _originalCulture;

    /// <summary>
    /// C:\
    ///   Users
    ///     Locked (Unreadable)
    ///     big.bin 12.6 MB, hard link 42, counted under C:\Data\same.bin
    ///   Data
    ///     cloud.docx (CloudOnly)
    ///     Junction (Link)
    ///     same.bin 12.6 MB, hard link 42, carries the size (smallest path)
    /// </summary>
    private static TreeViewModel CreateViewModel()
    {
        var builder = new ItemTreeBuilder();
        foreach (var record in new ItemRecord[]
                 {
                     new(1, 0, @"C:\", 0, 0, Modified, ItemFlags.Folder, 0),
                     new(2, 1, "Users", 0, 0, Modified, ItemFlags.Folder, 0),
                     new(3, 2, "Locked", 0, 0, Modified, ItemFlags.Folder | ItemFlags.Unreadable, 0),
                     new(4, 2, "big.bin", 13_207_024, 13_207_024, Modified, ItemFlags.None, 42),
                     new(5, 1, "Data", 0, 0, Modified, ItemFlags.Folder, 0),
                     new(6, 5, "cloud.docx", 0, 70_000, Modified, ItemFlags.CloudOnly, 0),
                     new(7, 5, "Junction", 0, 0, Modified, ItemFlags.Folder | ItemFlags.Link, 0),
                     new(8, 5, "same.bin", 13_207_024, 13_207_024, Modified, ItemFlags.None, 42),
                 })
        {
            builder.Add(record);
        }

        var viewModel = new TreeViewModel(builder.Build());
        viewModel.Expand(Row(viewModel, "Users"));
        viewModel.Expand(Row(viewModel, "Data"));
        return viewModel;
    }

    private static RowViewModel Row(TreeViewModel viewModel, string name) => viewModel.Rows.Single(r => r.Name == name);

    [TestMethod]
    public void given_folder_above_an_unreadable_folder_when_shown_then_its_size_text_starts_with_at_least()
    {
        var viewModel = CreateViewModel();

        Assert.IsTrue(Row(viewModel, "Users").IsLowerBound);
        Assert.AreEqual("≥ 0 bytes", Row(viewModel, "Users").SizeOnDiskText);
        Assert.AreEqual("≥ 12.6 MB", Row(viewModel, @"C:\").SizeOnDiskText);
    }

    [TestMethod]
    public void given_unreadable_folder_when_shown_then_its_own_size_is_a_question_mark()
    {
        var locked = Row(CreateViewModel(), "Locked");

        Assert.IsTrue(locked.IsUnreadable);
        Assert.AreEqual("?", locked.SizeOnDiskText);
    }

    [TestMethod]
    public void given_exact_folder_when_shown_then_its_size_text_has_no_prefix()
    {
        var data = Row(CreateViewModel(), "Data");

        Assert.IsFalse(data.IsLowerBound);
        Assert.AreEqual("12.6 MB", data.SizeOnDiskText);
    }

    [TestMethod]
    public void given_link_and_cloud_only_items_when_shown_then_their_rows_say_so()
    {
        var viewModel = CreateViewModel();

        Assert.IsTrue(Row(viewModel, "Junction").IsLink);
        Assert.IsFalse(Row(viewModel, "Junction").HasChildren);
        Assert.IsTrue(Row(viewModel, "cloud.docx").IsCloudOnly);
        Assert.IsFalse(Row(viewModel, "cloud.docx").IsLink);
    }

    [TestMethod]
    public void given_hard_link_not_carrying_the_size_when_shown_then_it_names_the_carrier_and_shows_its_own_size()
    {
        var viewModel = CreateViewModel();

        var other = Row(viewModel, "big.bin");
        Assert.AreEqual(@"C:\Data\same.bin", other.HardLinkCountedUnder);
        Assert.AreEqual(@"Hard link: counted under C:\Data\same.bin", other.HardLinkToolTip);
        Assert.AreEqual("12.6 MB", other.SizeOnDiskText);
        Assert.IsNull(Row(viewModel, "same.bin").HardLinkCountedUnder);
        Assert.IsNull(Row(viewModel, "same.bin").HardLinkToolTip);
    }
}
