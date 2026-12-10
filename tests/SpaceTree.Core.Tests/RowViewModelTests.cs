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

    [TestMethod]
    public void given_items_when_shown_then_logical_size_uses_the_size_format_with_the_same_prefixes()
    {
        var viewModel = CreateViewModel();

        Assert.AreEqual("68.4 KB", Row(viewModel, "cloud.docx").LogicalSizeText);
        Assert.AreEqual(70_000, Row(viewModel, "cloud.docx").LogicalSize);
        Assert.AreEqual("≥ 0 bytes", Row(viewModel, "Users").LogicalSizeText);
        Assert.AreEqual("?", Row(viewModel, "Locked").LogicalSizeText);
    }

    [TestMethod]
    public void given_items_when_shown_then_percent_of_parent_has_one_decimal_and_a_percent_sign()
    {
        var viewModel = CreateViewModel();

        Assert.AreEqual("100.0 %", Row(viewModel, @"C:\").PercentOfParentText);
        Assert.AreEqual(100.0, Row(viewModel, "Data").PercentOfParent, 1e-9);
        Assert.AreEqual("100.0 %", Row(viewModel, "Data").PercentOfParentText);
        Assert.AreEqual("0.0 %", Row(viewModel, "Users").PercentOfParentText);
        Assert.AreEqual("0.0 %", Row(viewModel, "big.bin").PercentOfParentText, "its parent's size is 0");
        Assert.AreEqual("?", Row(viewModel, "Locked").PercentOfParentText, "its size is unknown");
    }

    [TestMethod]
    public void given_item_with_no_readable_date_when_shown_then_last_modified_is_blank()
    {
        var builder = new ItemTreeBuilder();
        builder.Add(new ItemRecord(1, 0, @"C:\", 0, 0, DateTime.MinValue, ItemFlags.Folder, 0));

        Assert.AreEqual("", new TreeViewModel(builder.Build()).Rows[0].LastModifiedText);
    }

    [TestMethod]
    public void given_items_when_shown_then_counts_are_blank_for_files_unknown_for_unreadable_and_at_least_for_lower_bounds()
    {
        var viewModel = CreateViewModel();

        Assert.AreEqual("2|1", $"{Row(viewModel, "Data").FilesText}|{Row(viewModel, "Data").FoldersText}");
        Assert.AreEqual("≥ 3|≥ 4", $"{Row(viewModel, @"C:\").FilesText}|{Row(viewModel, @"C:\").FoldersText}");
        Assert.AreEqual("?|?", $"{Row(viewModel, "Locked").FilesText}|{Row(viewModel, "Locked").FoldersText}");
        Assert.AreEqual("|", $"{Row(viewModel, "big.bin").FilesText}|{Row(viewModel, "big.bin").FoldersText}");
        Assert.AreEqual(2, Row(viewModel, "Data").Files);
        Assert.AreEqual(1, Row(viewModel, "Data").Folders);
    }

    [TestMethod]
    public void given_large_counts_when_shown_then_they_are_grouped_in_the_current_culture()
    {
        var builder = new ItemTreeBuilder();
        builder.Add(new ItemRecord(1, 0, @"C:\", 0, 0, Modified, ItemFlags.Folder, 0));
        for (ulong id = 2; id < 1_202; id++)
        {
            builder.Add(new ItemRecord(id, 1, $"f{id}", 0, 0, Modified, ItemFlags.None, 0));
        }

        Assert.AreEqual("1,200", new TreeViewModel(builder.Build()).Rows[0].FilesText);
    }

    [TestMethod]
    public void given_item_when_shown_then_last_modified_is_local_time_in_the_short_culture_format()
    {
        var row = Row(CreateViewModel(), "Data");

        Assert.AreEqual(Modified.ToLocalTime(), row.LastModified);
        Assert.AreEqual(Modified.ToLocalTime().ToString("g", CultureInfo.InvariantCulture), row.LastModifiedText);
    }
}
