namespace SpaceTree.Core.Ntfs;

/// <summary>Turns the parsed MFT records of one file into the <see cref="FileState"/> a Catch-up applies.</summary>
public static class FileStateFactory
{
    private const ulong FirstUserRecord = 24;
    private const ulong RootRecord = 5;

    /// <summary>NTFS metadata files ($MFT, $LogFile, ...: records 0 to 23 except the root folder) are never Items.</summary>
    public static bool IsMetadataFile(ulong fileId)
    {
        var number = fileId & MftRecordParser.RecordNumberMask;
        return number < FirstUserRecord && number != RootRecord;
    }

    /// <summary>The state of a file that no longer exists (or never was an Item).</summary>
    public static FileState Missing(ulong fileId) =>
        new(fileId, Exists: false, [], SizeOnDisk: 0, LogicalSize: 0, DateTime.MinValue, ItemFlags.None);

    /// <summary>
    /// Maps a file's base record, with its extension records merged in, to a <see cref="FileState"/> the way a Fast Scan
    /// maps it to Items: every <c>$FILE_NAME</c> except the DOS names is a name; sizes, flags and Links follow the same rules.
    /// </summary>
    /// <param name="fileId">The file reference asked for.</param>
    /// <param name="record">The record found for it.</param>
    /// <param name="extensions">The extension records of <paramref name="record"/>, if it has an <c>$ATTRIBUTE_LIST</c>.</param>
    /// <returns>A state with <see cref="FileState.Exists"/> false when the record is free, an extension record, or has another sequence number.</returns>
    public static FileState Create(ulong fileId, ParsedRecord record, IReadOnlyList<ParsedRecord> extensions)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(extensions);
        if (!record.InUse
            || record.BaseRecordReference != 0
            || record.RecordNumber != (fileId & MftRecordParser.RecordNumberMask)
            || record.SequenceNumber != (ushort)(fileId >> 48))
        {
            return Missing(fileId);
        }

        var names = new List<(ulong ParentFileId, string Name)>(record.Names);
        var reparseTag = record.ReparseTag;
        ParsedRecord? extensionData = null;
        foreach (var extension in extensions)
        {
            names.AddRange(extension.Names);
            if (extension.HasData)
            {
                extensionData ??= extension;
            }

            if (reparseTag == 0)
            {
                reparseTag = extension.ReparseTag;
            }
        }

        var (flags, sizeOnDisk, logicalSize) = MftItemFacts.Describe(record, extensionData, MftItemFacts.IsLink(reparseTag));
        return new FileState(fileId, Exists: true, names, sizeOnDisk, logicalSize, record.LastModifiedUtc ?? DateTime.MinValue, flags);
    }
}
