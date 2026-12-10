using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

/// <summary>The decisions behind the real Windows right-click menu: when it can be built, which verbs go, what to Refresh.</summary>
[TestClass]
public sealed class ShellMenuPolicyTests
{
    [TestMethod]
    public void given_one_path_when_finding_the_shared_parent_then_it_is_the_folder_holding_it()
    {
        Assert.AreEqual(@"C:\Users\Ann", ShellMenuPolicy.SharedParent([@"C:\Users\Ann\notes.txt"]));
    }

    [TestMethod]
    public void given_several_paths_in_one_folder_when_finding_the_shared_parent_then_it_is_that_folder()
    {
        Assert.AreEqual(@"C:\Users\Ann", ShellMenuPolicy.SharedParent([@"C:\Users\Ann\a.txt", @"C:\Users\Ann\Videos", @"c:\users\ann\b.txt"]));
    }

    [TestMethod]
    public void given_paths_in_different_folders_when_finding_the_shared_parent_then_there_is_none()
    {
        Assert.IsNull(ShellMenuPolicy.SharedParent([@"C:\Users\Ann\a.txt", @"C:\Users\Bob\b.txt"]));
    }

    [TestMethod]
    public void given_a_folder_and_a_file_inside_it_when_finding_the_shared_parent_then_there_is_none()
    {
        Assert.IsNull(ShellMenuPolicy.SharedParent([@"C:\Users\Ann", @"C:\Users\Ann\a.txt"]));
    }

    [TestMethod]
    public void given_no_paths_when_finding_the_shared_parent_then_there_is_none()
    {
        Assert.IsNull(ShellMenuPolicy.SharedParent([]));
    }

    [TestMethod]
    public void given_a_volume_root_when_finding_the_shared_parent_then_there_is_none()
    {
        Assert.IsNull(ShellMenuPolicy.SharedParent([@"C:\"]));
    }

    [TestMethod]
    public void given_an_item_directly_in_a_volume_root_when_finding_the_shared_parent_then_it_is_the_root_with_its_backslash()
    {
        Assert.AreEqual(@"C:\", ShellMenuPolicy.SharedParent([@"C:\pagefile.sys"]));
    }

    [TestMethod]
    public void given_a_trailing_backslash_when_finding_the_shared_parent_then_it_is_ignored()
    {
        Assert.AreEqual(@"C:\Users", ShellMenuPolicy.SharedParent([@"C:\Users\Ann\"]));
    }

    [TestMethod]
    public void given_a_unc_path_when_finding_the_shared_parent_then_it_is_the_containing_folder()
    {
        Assert.AreEqual(@"\\server\share\dir", ShellMenuPolicy.SharedParent([@"\\server\share\dir\f.txt"]));
    }

    [TestMethod]
    public void given_a_unc_share_root_when_finding_the_shared_parent_then_there_is_none()
    {
        Assert.IsNull(ShellMenuPolicy.SharedParent([@"\\server\share"]));
    }

    [TestMethod]
    [DataRow("delete")]
    [DataRow("Delete")]
    [DataRow("DELETE")]
    public void given_the_delete_verb_in_any_case_when_filtering_then_it_is_removed(string verb)
    {
        Assert.IsTrue(ShellMenuPolicy.IsRemovedVerb(verb));
    }

    [TestMethod]
    [DataRow("open")]
    [DataRow("copy")]
    [DataRow("cut")]
    [DataRow("rename")]
    [DataRow("properties")]
    [DataRow("deletefoo")]
    [DataRow("")]
    [DataRow(null)]
    public void given_any_other_verb_when_filtering_then_it_is_kept(string? verb)
    {
        Assert.IsFalse(ShellMenuPolicy.IsRemovedVerb(verb));
    }

    [TestMethod]
    public void given_a_selection_in_one_folder_when_asking_what_to_refresh_then_it_is_that_folder_once()
    {
        CollectionAssert.AreEqual(new[] { @"C:\Users\Ann" }, ShellMenuPolicy.RefreshTargets([@"C:\Users\Ann\a.txt", @"C:\Users\Ann\b.txt"]).ToArray());
    }

    [TestMethod]
    public void given_a_selection_across_folders_when_asking_what_to_refresh_then_it_is_each_parent_once()
    {
        CollectionAssert.AreEqual(
            new[] { @"C:\Users\Ann", @"C:\Users\Bob" },
            ShellMenuPolicy.RefreshTargets([@"C:\Users\Ann\a.txt", @"C:\Users\Bob\b.txt", @"c:\users\ann\c.txt"]).ToArray());
    }

    [TestMethod]
    public void given_a_volume_root_when_asking_what_to_refresh_then_the_root_itself_is_refreshed()
    {
        CollectionAssert.AreEqual(new[] { @"C:\" }, ShellMenuPolicy.RefreshTargets([@"C:\"]).ToArray());
    }
}
