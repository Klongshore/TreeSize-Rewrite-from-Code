namespace SpaceTree.Core.Ntfs;

/// <summary>What a parsed MFT record says about the Item it names: its flags and sizes. Shared by Fast Scan and Catch-up.</summary>
internal static class MftItemFacts
{
    private const uint MountPointTag = 0xA0000003;
    private const uint SymbolicLinkTag = 0xA000000C;
    private const FileAttributes RecallOnOpen = (FileAttributes)0x40000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;

    /// <summary>Junctions and symbolic links are Links; every other reparse tag (OneDrive, deduplication) is an ordinary Item.</summary>
    public static bool IsLink(uint reparseTag) => reparseTag is MountPointTag or SymbolicLinkTag;

    /// <param name="record">The base record.</param>
    /// <param name="extensionData">An extension record holding the unnamed <c>$DATA</c> when the base record doesn't; else null.</param>
    /// <param name="isLink">Whether the Item is a junction or symbolic link.</param>
    public static (ItemFlags Flags, long SizeOnDisk, long LogicalSize) Describe(ParsedRecord record, ParsedRecord? extensionData, bool isLink)
    {
        if (record.IsDirectory || isLink)
        {
            // Folders report 0 (Core computes their totals); Links are never followed, so they have no size.
            var folderFlags = (record.IsDirectory ? ItemFlags.Folder : ItemFlags.None) | (isLink ? ItemFlags.Link : ItemFlags.None);
            return (folderFlags, 0, 0);
        }

        var data = record.HasData ? record : extensionData ?? record;
        var attributes = record.Attributes;
        var flags = ItemFlags.None;
        if ((attributes & FileAttributes.Compressed) != 0)
        {
            flags |= ItemFlags.Compressed;
        }

        if ((attributes & FileAttributes.SparseFile) != 0)
        {
            flags |= ItemFlags.Sparse;
        }

        if ((attributes & (FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess)) != 0)
        {
            flags |= ItemFlags.CloudOnly;
        }

        // Windows reports a resident file's allocation as its length rounded up to 8 bytes; match the Walk Scan.
        var sizeOnDisk = data.IsResidentData ? (data.LogicalSize + 7) & ~7L : data.SizeOnDisk;
        return (flags, sizeOnDisk, data.LogicalSize);
    }
}
