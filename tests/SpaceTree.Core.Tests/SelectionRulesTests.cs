using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class SelectionRulesTests
{
    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private static ItemRecord Folder(ulong id, ulong parentId, string name) => new(id, parentId, name, 0, 0, Modified, ItemFlags.Folder, 0);

    private static ItemRecord File(ulong id, ulong parentId, string name) => new(id, parentId, name, 10, 10, Modified, ItemFlags.None, 0);

    private static ItemTree Build(params ItemRecord[] records)
    {
        var builder = new ItemTreeBuilder();
        foreach (var record in records)
        {
            builder.Add(record);
        }

        return builder.Build();
    }

    private static IEnumerable<Item> Flatten(Item item) => new[] { item }.Concat((item.Children ?? []).SelectMany(Flatten));

    private static Item At(ItemTree tree, string path) => Flatten(tree.Root).Single(i => i.FullPath == path);

    [TestMethod]
    public void given_a_folder_and_a_file_inside_it_when_taking_top_level_then_only_the_folder_is_kept()
    {
        var tree = Build(Folder(1, 0, @"C:\"), Folder(2, 1, "Users"), File(3, 2, "a.bin"), File(4, 1, "b.bin"));

        var result = SelectionRules.TopLevel([At(tree, @"C:\Users"), At(tree, @"C:\Users\a.bin"), At(tree, @"C:\b.bin")]);

        CollectionAssert.AreEquivalent(new[] { @"C:\Users", @"C:\b.bin" }, result.Select(i => i.FullPath).ToArray());
    }

    [TestMethod]
    public void given_the_scan_root_when_taking_top_level_then_it_is_dropped()
    {
        var tree = Build(Folder(1, 0, @"C:\"), File(2, 1, "a.bin"));

        var result = SelectionRules.TopLevel([tree.Root, At(tree, @"C:\a.bin")]);

        Assert.AreEqual(1, result.Count);
        Assert.AreEqual(@"C:\a.bin", result[0].FullPath);
    }

    [TestMethod]
    public void given_two_items_whose_paths_differ_only_in_case_when_taking_top_level_then_the_first_is_kept()
    {
        var tree = Build(Folder(1, 0, @"C:\"), File(2, 1, "a.bin"), File(3, 1, "A.BIN"));
        var first = At(tree, @"C:\a.bin");
        var second = At(tree, @"C:\A.BIN");

        var result = SelectionRules.TopLevel([second, first]);

        Assert.AreEqual(1, result.Count);
        Assert.AreSame(second, result[0]);
    }
}
