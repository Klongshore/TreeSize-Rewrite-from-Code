namespace SpaceTree.Core.Ntfs;

/// <summary>
/// Turns parsed MFT records into <see cref="ItemRecord"/>s: merges extension records into their base record, leaves
/// out NTFS metadata files and everything under <c>$Extend</c>, and emits only the Scan Root and its descendants.
/// </summary>
internal sealed class MftItemEmitter
{
    private const ulong RootRecord = 5;
    private const ulong FirstUserRecord = 24;
    private const ulong ExtraNameIdBit = 0x8000_0000_0000_0000;
    private const uint MountPointTag = 0xA0000003;
    private const uint SymbolicLinkTag = 0xA000000C;
    private const FileAttributes RecallOnOpen = (FileAttributes)0x40000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;

    private readonly ParsedRecord?[] _records;

    /// <summary>What extension records add to a base record; only base records that have extension records appear.</summary>
    private readonly Dictionary<ulong, Extension> _extensions = [];

    /// <summary>Per record: whether the Items named inside it (as a folder) are emitted. See <see cref="FolderState"/>.</summary>
    private readonly FolderState[] _folderStates;

    /// <summary>Scratch list for <see cref="IsIncludedFolder"/>, reused to spare an allocation per name.</summary>
    private readonly List<ulong> _visited = [];

    public MftItemEmitter(ParsedRecord?[] records)
    {
        _records = records;
        _folderStates = new FolderState[records.Length];
        MergeExtensionRecords();
    }

    private enum FolderState : byte
    {
        Unknown,
        Visiting,
        Included,
        Excluded,
    }

    /// <summary>Finds a folder by walking path components down from the root folder (case-insensitive).</summary>
    /// <param name="components">The folder's path below the Volume root; empty for the root folder itself.</param>
    /// <returns>The folder's record number, or null when there is no such folder or the path goes through a Link.</returns>
    public ulong? ResolveFolder(IReadOnlyList<string> components)
    {
        if (!IsBaseRecord(RootRecord, out _))
        {
            return null;
        }

        var current = RootRecord;
        foreach (var component in components)
        {
            var parentReference = FileReference(current);
            ulong? found = null;
            for (ulong number = FirstUserRecord; number < (ulong)_records.Length && found is null; number++)
            {
                if (IsBaseRecord(number, out var record) && record.IsDirectory
                    && NamesOf(number, record).Any(n => n.ParentReference == parentReference
                        && string.Equals(n.Name, component, StringComparison.OrdinalIgnoreCase)))
                {
                    found = number;
                }
            }

            // A Link component can't be followed through the MFT (a Walk Scan follows it).
            if (found is null || IsLink(found.Value, _records[found.Value]!))
            {
                return null;
            }

            current = found.Value;
        }

        return current;
    }

    /// <summary>Emits the Scan Root folder (ParentId 0, named <paramref name="scanRootName"/>) and every Item below it.</summary>
    public void Emit(ulong scanRootRecord, string scanRootName, IItemSink sink, CancellationToken ct)
    {
        _folderStates[scanRootRecord] = FolderState.Included;
        var root = _records[scanRootRecord]!;
        var rootId = FileReference(scanRootRecord);
        sink.Add(new ItemRecord(rootId, 0, scanRootName, 0, 0, root.LastModifiedUtc ?? DateTime.MinValue, ItemFlags.Folder, rootId));

        ulong extraNames = 0;
        for (ulong number = FirstUserRecord; number < (ulong)_records.Length; number++)
        {
            if ((number & 0xFFFF) == 0 && ct.IsCancellationRequested)
            {
                return;
            }

            if (number == scanRootRecord || !IsBaseRecord(number, out var record))
            {
                continue;
            }

            var fileId = FileReference(number);
            var first = true;
            foreach (var (parentReference, name) in NamesOf(number, record))
            {
                if (!IsIncludedFolder(parentReference))
                {
                    continue;
                }

                var id = fileId;
                if (!first)
                {
                    // A file reference with a sequence number of 0x8000 or more has bit 63 set too: skip those Ids.
                    do
                    {
                        id = ExtraNameIdBit | ++extraNames;
                    }
                    while (IsCurrent(id));
                }

                first = false;
                sink.Add(ToItemRecord(number, record, id, parentReference, name, fileId));
            }
        }
    }

    private ItemRecord ToItemRecord(ulong number, ParsedRecord record, ulong id, ulong parentId, string name, ulong fileId)
    {
        _extensions.TryGetValue(number, out var extension);
        var lastModified = record.LastModifiedUtc ?? DateTime.MinValue;
        var isLink = IsLink(number, record);
        if (record.IsDirectory || isLink)
        {
            // Folders report 0 (Core computes their totals); Links are never followed, so they have no size.
            var flags = (record.IsDirectory ? ItemFlags.Folder : ItemFlags.None) | (isLink ? ItemFlags.Link : ItemFlags.None);
            return new ItemRecord(id, parentId, name, 0, 0, lastModified, flags, fileId);
        }

        var data = record.HasData ? record : extension?.Data ?? record;
        var attributes = record.Attributes;
        var fileFlags = ItemFlags.None;
        if ((attributes & FileAttributes.Compressed) != 0)
        {
            fileFlags |= ItemFlags.Compressed;
        }

        if ((attributes & FileAttributes.SparseFile) != 0)
        {
            fileFlags |= ItemFlags.Sparse;
        }

        if ((attributes & (FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess)) != 0)
        {
            fileFlags |= ItemFlags.CloudOnly;
        }

        // Windows reports a resident file's allocation as its length rounded up to 8 bytes; match the Walk Scan.
        var sizeOnDisk = data.IsResidentData ? (data.LogicalSize + 7) & ~7L : data.SizeOnDisk;
        return new ItemRecord(id, parentId, name, sizeOnDisk, data.LogicalSize, lastModified, fileFlags, fileId);
    }

    /// <summary>True when the Items named in this folder are emitted: it lies at or below the Scan Root, through no Link.</summary>
    private bool IsIncludedFolder(ulong parentReference)
    {
        var start = parentReference & MftRecordParser.RecordNumberMask;
        if (start >= (ulong)_records.Length || !IsCurrent(parentReference))
        {
            return false;
        }

        var visited = _visited;
        visited.Clear();
        var current = start;
        var state = _folderStates[current];
        while (state == FolderState.Unknown)
        {
            if (!IsBaseRecord(current, out var record) || !record.IsDirectory || IsLink(current, record) || current < FirstUserRecord
                || !NamesOf(current, record).Any() || !IsCurrent(NamesOf(current, record).First().ParentReference))
            {
                state = FolderState.Excluded;  // also ends every chain at the root folder when the Scan Root is below it
                break;
            }

            _folderStates[current] = FolderState.Visiting;
            visited.Add(current);
            current = NamesOf(current, record).First().ParentReference & MftRecordParser.RecordNumberMask;
            state = _folderStates[current];
        }

        // A chain that loops back on itself (a corrupt MFT) never reaches the Scan Root.
        var result = state == FolderState.Included ? FolderState.Included : FolderState.Excluded;
        foreach (var number in visited)
        {
            _folderStates[number] = result;
        }

        if (_folderStates[start] == FolderState.Unknown)
        {
            _folderStates[start] = result;
        }

        return result == FolderState.Included;
    }

    /// <summary>True when the reference's record exists and still has the reference's sequence number.</summary>
    private bool IsCurrent(ulong reference)
    {
        var number = reference & MftRecordParser.RecordNumberMask;
        return number < (ulong)_records.Length
            && _records[number] is { InUse: true } record
            && record.SequenceNumber == (ushort)(reference >> 48);
    }

    private bool IsLink(ulong number, ParsedRecord record)
    {
        var tag = record.ReparseTag;
        if (tag == 0 && _extensions.TryGetValue(number, out var extension))
        {
            tag = extension.ReparseTag;
        }

        return tag is MountPointTag or SymbolicLinkTag;
    }

    private bool IsBaseRecord(ulong number, out ParsedRecord record)
    {
        record = _records[number]!;
        return record is { InUse: true, BaseRecordReference: 0 };
    }

    private IEnumerable<(ulong ParentReference, string Name)> NamesOf(ulong number, ParsedRecord record) =>
        _extensions.TryGetValue(number, out var extension) ? record.Names.Concat(extension.Names) : record.Names;

    private ulong FileReference(ulong number) => ((ulong)_records[number]!.SequenceNumber << 48) | number;

    private void MergeExtensionRecords()
    {
        foreach (var record in _records)
        {
            if (record is not { InUse: true, BaseRecordReference: not 0 } || !IsCurrent(record.BaseRecordReference))
            {
                continue;
            }

            var baseNumber = record.BaseRecordReference & MftRecordParser.RecordNumberMask;
            if (!_extensions.TryGetValue(baseNumber, out var extension))
            {
                extension = new Extension();
                _extensions.Add(baseNumber, extension);
            }

            extension.Names.AddRange(record.Names);
            if (record.HasData)
            {
                extension.Data ??= record;
            }

            if (record.ReparseTag != 0)
            {
                extension.ReparseTag = record.ReparseTag;
            }
        }
    }

    private sealed class Extension
    {
        public List<(ulong ParentReference, string Name)> Names { get; } = [];

        public ParsedRecord? Data { get; set; }

        public uint ReparseTag { get; set; }
    }
}
