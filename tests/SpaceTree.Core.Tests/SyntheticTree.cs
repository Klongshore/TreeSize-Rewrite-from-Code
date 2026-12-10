namespace SpaceTree.Core.Tests;

/// <summary>Builds big trees for the performance tests.</summary>
internal static class SyntheticTree
{
    public const int FolderCount = 1_000;
    public const int FilesPerFolder = 999;

    /// <summary>A Scan Root holding 1,000 folders of 999 files each: 1,000,001 Items.</summary>
    public static ItemTree Build()
    {
        var modified = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var builder = new ItemTreeBuilder();
        builder.Add(new ItemRecord(1, 0, @"C:\", 0, 0, modified, ItemFlags.Folder, 0));
        ulong nextId = 2;
        for (var f = 0; f < FolderCount; f++)
        {
            var folderId = nextId++;
            builder.Add(new ItemRecord(folderId, 1, $"folder{f:D4}", 0, 0, modified, ItemFlags.Folder, folderId));
            for (var i = 0; i < FilesPerFolder; i++)
            {
                var fileId = nextId++;
                long size = (long)(fileId * 4096 % 10_000_000);
                builder.Add(new ItemRecord(fileId, folderId, $"file{i:D4}.bin", size, size - 1, modified.AddSeconds(i), ItemFlags.None, fileId));
            }
        }

        return builder.Build();
    }
}
