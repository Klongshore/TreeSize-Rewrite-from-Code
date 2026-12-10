namespace SpaceTree.Core.Ntfs;

/// <summary>What a Fast Scan or Catch-up needs from one MFT record (a base record or an extension record).</summary>
public sealed class ParsedRecord
{
    /// <summary>The record's index in the MFT (the low 48 bits of its file reference).</summary>
    public required ulong RecordNumber { get; init; }

    /// <summary>The record's sequence number (the high 16 bits of its file reference).</summary>
    public required ushort SequenceNumber { get; init; }

    /// <summary>Header flag 0x1. Records not in use are free slots and describe no Item.</summary>
    public required bool InUse { get; init; }

    /// <summary>Header flag 0x2.</summary>
    public required bool IsDirectory { get; init; }

    /// <summary>Non-zero for an extension record: the file reference of the base record it belongs to.</summary>
    public required ulong BaseRecordReference { get; init; }

    /// <summary>Windows file attributes from <c>$STANDARD_INFORMATION</c>; 0 when the record has none.</summary>
    public FileAttributes Attributes { get; init; }

    /// <summary>Last modified time from <c>$STANDARD_INFORMATION</c>; null when the record has none (extension records).</summary>
    public DateTime? LastModifiedUtc { get; init; }

    /// <summary>Every non-DOS <c>$FILE_NAME</c>: one per hard link, with the parent folder's file reference.</summary>
    public IReadOnlyList<(ulong ParentReference, string Name)> Names { get; init; } = [];

    /// <summary>Logical Size from the unnamed <c>$DATA</c>; 0 when <see cref="HasData"/> is false.</summary>
    public long LogicalSize { get; init; }

    /// <summary>Size on Disk from the unnamed <c>$DATA</c>; 0 when <see cref="HasData"/> is false or the data is resident.</summary>
    public long SizeOnDisk { get; init; }

    /// <summary>True when the record holds the unnamed <c>$DATA</c> (resident, or non-resident with StartVcn 0).</summary>
    public bool HasData { get; init; }

    /// <summary>The unnamed <c>$DATA</c> is resident: its bytes live inside the MFT record.</summary>
    public bool IsResidentData { get; init; }

    /// <summary>The unnamed <c>$DATA</c> has the compressed flag (0x0001).</summary>
    public bool IsCompressed { get; init; }

    /// <summary>The unnamed <c>$DATA</c> has the sparse flag (0x8000).</summary>
    public bool IsSparse { get; init; }

    /// <summary>The <c>$REPARSE_POINT</c> tag; 0 when the record has none.</summary>
    public uint ReparseTag { get; init; }

    /// <summary>The record has an <c>$ATTRIBUTE_LIST</c>, so some attributes live in extension records.</summary>
    public bool HasAttributeList { get; init; }

    /// <summary>The <c>$ATTRIBUTE_LIST</c> is non-resident, so which records hold the rest of the attributes isn't known.</summary>
    public bool AttributeListIsNonResident { get; init; }

    /// <summary>File references of the other records this file's <c>$ATTRIBUTE_LIST</c> (resident) points at: its extension records.</summary>
    public IReadOnlyList<ulong> ExtensionRecordReferences { get; init; } = [];

    /// <summary>
    /// The data-run bytes of the StartVcn 0 piece of the unnamed non-resident <c>$DATA</c>, for record 0 (<c>$MFT</c>)
    /// only, so a Fast Scan can locate the MFT (decode with <see cref="DataRunDecoder"/>). Null for every other record.
    /// When record 0 has an <c>$ATTRIBUTE_LIST</c> (a heavily fragmented MFT), later pieces of its <c>$DATA</c> live in
    /// extension records, and these runs cover only the start of the MFT.
    /// </summary>
    public byte[]? DataRuns { get; init; }

    /// <summary>
    /// Every piece of the unnamed non-resident <c>$DATA</c> held by record 0 (<c>$MFT</c>) or by one of its extension
    /// records (a heavily fragmented MFT keeps its later runs there). Together they map the whole MFT. Empty for every
    /// other record.
    /// </summary>
    public IReadOnlyList<MftDataPiece> MftDataPieces { get; init; } = [];
}

/// <summary>One piece of the <c>$MFT</c>'s <c>$DATA</c> run list.</summary>
/// <param name="StartVcn">The first cluster of the MFT (virtual cluster number) these runs describe.</param>
/// <param name="Runs">Data-run bytes; decode with <see cref="DataRunDecoder"/>.</param>
public readonly record struct MftDataPiece(long StartVcn, byte[] Runs);
