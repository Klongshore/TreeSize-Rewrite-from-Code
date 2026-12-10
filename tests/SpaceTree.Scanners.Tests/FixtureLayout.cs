namespace SpaceTree.Scanners.Tests;

public enum FixtureItemKind
{
    File,
    Folder,
    Junction,
    SymbolicLink,
}

/// <param name="RelativePath">Path below the fixture folder, separated by '\'.</param>
/// <param name="LogicalSize">Expected Logical Size; folders and Links report 0.</param>
/// <param name="Kind">What the fixture builder creates at this path.</param>
public sealed record FixtureItem(string RelativePath, long LogicalSize, FixtureItemKind Kind);

/// <summary>
/// The known layout <see cref="NtfsFixture"/> builds under <c>&lt;test Volume&gt;\fixture</c>.
/// One table so the Walk Scan, Fast Scan and Catch-up tests all check against the same expectations.
/// </summary>
public static class FixtureLayout
{
    public const long OneMegabyte = 1024 * 1024;

    public const string SizesFolder = "sizes";
    public const string TinyFile = "tiny.txt";
    public const string HardLinkTarget = @"links\a\data.bin";
    public const string HardLink = @"links\b\data-link.bin";
    public const string Junction = "junction";
    public const string SymbolicLink = "symlink-dir";
    public const string CompressedFile = "compressed.bin";
    public const string SparseFile = "sparse.bin";
    public const string DeniedFolder = "denied";
    public const string DeniedFile = @"denied\inner.txt";

    public const long TinyFileSize = 100;
    public const long SparseFileSize = 100 * OneMegabyte;
    public const long SparseFileWrittenBytes = 64 * 1024;
    public const long DeniedFileSize = 10;

    /// <summary>File sizes around one 4 KB cluster, plus a large file.</summary>
    public static IReadOnlyList<long> Sizes { get; } = [0, 1, 4095, 4096, 4097, 10_000_000];

    /// <summary>Folders leading to <see cref="LongFile"/>; together they make a relative path over 300 characters.</summary>
    public static IReadOnlyList<string> LongPathFolders { get; } =
        ["long", .. Enumerable.Range(1, 5).Select(level => $"level{level}-".PadRight(60, 'x'))];

    public static string LongFile { get; } = string.Join('\\', [.. LongPathFolders, "long.txt"]);

    public const long LongFileSize = 300;

    public static string SizeFile(long size) => $@"{SizesFolder}\{size}.bin";

    /// <summary>Every Item below the fixture folder (the fixture folder itself is not listed).</summary>
    public static IReadOnlyList<FixtureItem> Items { get; } = BuildItems();

    /// <summary>True for Items inside <see cref="DeniedFolder"/>, which a Scan can't list.</summary>
    public static bool IsInsideDeniedFolder(FixtureItem item) =>
        item.RelativePath.StartsWith(DeniedFolder + @"\", StringComparison.OrdinalIgnoreCase);

    private static List<FixtureItem> BuildItems()
    {
        var items = new List<FixtureItem> { new(SizesFolder, 0, FixtureItemKind.Folder) };
        items.AddRange(Sizes.Select(size => new FixtureItem(SizeFile(size), size, FixtureItemKind.File)));
        items.AddRange(
        [
            new(TinyFile, TinyFileSize, FixtureItemKind.File),
            new("links", 0, FixtureItemKind.Folder),
            new(@"links\a", 0, FixtureItemKind.Folder),
            new(HardLinkTarget, OneMegabyte, FixtureItemKind.File),
            new(@"links\b", 0, FixtureItemKind.Folder),
            new(HardLink, OneMegabyte, FixtureItemKind.File),
            new(Junction, 0, FixtureItemKind.Junction),
            new(SymbolicLink, 0, FixtureItemKind.SymbolicLink),
            new(CompressedFile, OneMegabyte, FixtureItemKind.File),
            new(SparseFile, SparseFileSize, FixtureItemKind.File),
            new(DeniedFolder, 0, FixtureItemKind.Folder),
            new(DeniedFile, DeniedFileSize, FixtureItemKind.File),
        ]);
        for (var depth = 1; depth <= LongPathFolders.Count; depth++)
        {
            items.Add(new FixtureItem(string.Join('\\', LongPathFolders.Take(depth)), 0, FixtureItemKind.Folder));
        }

        items.Add(new FixtureItem(LongFile, LongFileSize, FixtureItemKind.File));
        return items;
    }
}
