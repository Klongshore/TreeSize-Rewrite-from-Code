using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text;

namespace SpaceTree.Core;

/// <summary>
/// Saves and loads Indexes: one <c>{IndexKey}.stidx</c> file per Volume in a folder.
/// A file's last-write time records when it was last saved or loaded.
/// </summary>
public sealed class IndexStore
{
    private const string Extension = ".stidx";
    private const string TempExtension = ".stidx.tmp";
    /// <summary>Version 2 stores Item names as raw UTF-16 code units, so unpaired surrogates in NTFS names round-trip.</summary>
    private const int Version = 2;
    private const int MaxNameLength = 1 << 16;
    private const int BufferSize = 1 << 20;

    private static ReadOnlySpan<byte> Magic => "STIX"u8;

    private readonly string _folder;
    private readonly TimeProvider _timeProvider;

    /// <param name="folder">Where the Index files live; created if missing.</param>
    /// <param name="timeProvider">The clock used for last-write times and cleanup.</param>
    public IndexStore(string folder, TimeProvider timeProvider)
    {
        _folder = folder;
        _timeProvider = timeProvider;
        Directory.CreateDirectory(folder);
    }

    /// <summary>
    /// Writes <paramref name="tree"/> as the Index for <see cref="IndexHeader.IndexKey"/>, replacing any earlier one in a single move.
    /// The header's <see cref="IndexHeader.ItemCount"/> is ignored: the tree's real count is written.
    /// </summary>
    public void Save(ItemTree tree, IndexHeader header) => Save(Snapshot(tree), header);

    /// <summary>
    /// Copies every Item's saved fields, so the tree can change again while <see cref="Save(IndexSnapshot, IndexHeader)"/> writes
    /// them on another thread. Call it where the tree is changed (the UI thread): the copy is the tree as of the call.
    /// </summary>
    public static IndexSnapshot Snapshot(ItemTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        var records = new List<ItemRecord>();
        var stack = new Stack<Item>();
        stack.Push(tree.Root);
        while (stack.Count > 0)
        {
            var item = stack.Pop();
            records.Add(new ItemRecord(item.Id, item.Parent?.Id ?? 0UL, item.Name, item.OwnSizeOnDisk, item.OwnLogicalSize, item.OwnLastModifiedUtc, item.Flags, item.FileId));
            if (item.Children is { } children)
            {
                for (var i = children.Count - 1; i >= 0; i--)
                {
                    stack.Push(children[i]);
                }
            }
        }

        return new IndexSnapshot(records);
    }

    /// <summary>Writes a <see cref="Snapshot"/> like <see cref="Save(ItemTree, IndexHeader)"/>; safe to call on any thread.</summary>
    public void Save(IndexSnapshot snapshot, IndexHeader header)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var path = PathFor(header.IndexKey);
        var tempPath = Path.ChangeExtension(path, TempExtension);
        Directory.CreateDirectory(_folder);
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize))
            using (var writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(Magic);
                writer.Write(Version);
                writer.Write(header.IndexKey);
                writer.Write(header.ScanRootPath);
                writer.Write((byte)header.ScanKind);
                writer.Write(header.ScannedAtUtc.Ticks);
                writer.Write(header.Journal is not null);
                if (header.Journal is { } journal)
                {
                    writer.Write(journal.JournalId);
                    writer.Write(journal.NextUsn);
                }

                // The count isn't known until the Items are written, so patch it in afterwards.
                writer.Flush();
                var countPosition = stream.Position;
                writer.Write(0L);
                var count = WriteItems(writer, snapshot.Records);
                writer.Flush();
                stream.Position = countPosition;
                writer.Write(count);
            }

            // Stamp before the move (which keeps it), so a failure here can't leave a new Index behind a thrown Save.
            File.SetLastWriteTimeUtc(tempPath, Now);
            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    private static void WriteName(BinaryWriter writer, string name)
    {
        writer.Write(name.Length);
        writer.Write(MemoryMarshal.AsBytes(name.AsSpan()));
    }

    private static string ReadName(BinaryReader reader)
    {
        var length = reader.ReadInt32();
        if (length is < 0 or > MaxNameLength)
        {
            throw new InvalidDataException($"Name length {length} is out of range.");
        }

        if (length == 0)
        {
            return string.Empty;
        }

        Span<char> chars = length <= 256 ? stackalloc char[length] : new char[length];
        reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(chars));
        return new string(chars);
    }

    /// <summary>Writes every Item, parents before children.</summary>
    private static long WriteItems(BinaryWriter writer, List<ItemRecord> records)
    {
        foreach (var record in records)
        {
            writer.Write(record.Id);
            writer.Write(record.ParentId);
            writer.Write(record.FileId);
            WriteName(writer, record.Name);
            writer.Write(record.SizeOnDisk);
            writer.Write(record.LogicalSize);
            writer.Write(record.LastModifiedUtc.Ticks);
            writer.Write((int)record.Flags);
        }

        return records.Count;
    }

    /// <summary>
    /// Loads the Index for <paramref name="indexKey"/> and marks it as just used.
    /// A file whose contents are bad (bad magic, unknown version, another IndexKey, truncated or otherwise corrupt) is deleted;
    /// a file that can't be opened (locked, access denied) is kept. Never throws.
    /// </summary>
    /// <returns>False when there is no readable Index for the key.</returns>
    public bool TryLoad(string indexKey, [NotNullWhen(true)] out ItemTree? tree, [NotNullWhen(true)] out IndexHeader? header)
    {
        tree = null;
        header = null;
        string path;
        FileStream stream;
        try
        {
            path = PathFor(indexKey);
            if (!File.Exists(path))
            {
                return false;
            }

            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize);
        }
        catch (Exception)
        {
            // Missing, locked by another process or not ours to read: the file itself may be fine, so keep it.
            return false;
        }

        (ItemTree Tree, IndexHeader Header)? loaded;
        try
        {
            using (stream)
            using (var reader = new BinaryReader(stream, Encoding.UTF8))
            {
                loaded = Read(reader, indexKey);
            }
        }
        catch (Exception)
        {
            // Truncated or corrupt (EndOfStreamException, IOException, duplicate Ids, ...).
            loaded = null;
        }

        if (loaded is not { } result)
        {
            TryDelete(path);
            return false;
        }

        try
        {
            File.SetLastWriteTimeUtc(path, Now);
        }
        catch (Exception)
        {
            // Best effort: the Index loaded fine, it just may be cleaned up sooner.
        }

        (tree, header) = result;
        return true;
    }

    /// <summary>
    /// Reads just the header of the Index for <paramref name="indexKey"/>, without loading its Items or marking it as used.
    /// Never throws and never deletes.
    /// </summary>
    /// <returns>False when there is no readable Index for the key.</returns>
    public bool TryReadHeader(string indexKey, [NotNullWhen(true)] out IndexHeader? header)
    {
        header = null;
        try
        {
            var path = PathFor(indexKey);
            if (!File.Exists(path))
            {
                return false;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 4096);
            using var reader = new BinaryReader(stream, Encoding.UTF8);
            header = ReadHeader(reader, indexKey);
        }
        catch (Exception)
        {
            header = null;
        }

        return header is not null;
    }

    /// <summary>Reads an Index's header; null when it isn't one (bad magic, unknown version, another IndexKey, no Items).</summary>
    /// <exception cref="EndOfStreamException">The file is truncated.</exception>
    private static IndexHeader? ReadHeader(BinaryReader reader, string expectedIndexKey)
    {
        Span<byte> magic = stackalloc byte[4];
        reader.BaseStream.ReadExactly(magic);
        if (!magic.SequenceEqual(Magic) || reader.ReadInt32() != Version)
        {
            return null;
        }

        var indexKey = reader.ReadString();
        var scanRootPath = reader.ReadString();
        var scanKind = (ScanKind)reader.ReadByte();
        if (indexKey != expectedIndexKey || !Enum.IsDefined(scanKind))
        {
            return null;
        }

        var scannedAtUtc = new DateTime(reader.ReadInt64(), DateTimeKind.Utc);
        JournalPosition? journal = reader.ReadBoolean() ? new JournalPosition(reader.ReadUInt64(), reader.ReadInt64()) : null;
        var itemCount = reader.ReadInt64();
        return itemCount < 1 ? null : new IndexHeader(indexKey, scanRootPath, scanKind, scannedAtUtc, journal, itemCount);
    }

    /// <summary>Reads a whole Index; null when its header or Items don't add up.</summary>
    /// <exception cref="EndOfStreamException">The file is truncated.</exception>
    private static (ItemTree Tree, IndexHeader Header)? Read(BinaryReader reader, string expectedIndexKey)
    {
        if (ReadHeader(reader, expectedIndexKey) is not { } header)
        {
            return null;
        }

        var (indexKey, scanRootPath, scanKind, scannedAtUtc, journal, itemCount) = header;

        // The count comes from the file, so cap it: a corrupt header must not trigger a huge allocation.
        var builder = new ItemTreeBuilder((int)Math.Min(itemCount, 1 << 24));
        for (long i = 0; i < itemCount; i++)
        {
            var id = reader.ReadUInt64();
            var parentId = reader.ReadUInt64();
            var fileId = reader.ReadUInt64();
            var name = ReadName(reader);
            var sizeOnDisk = reader.ReadInt64();
            var logicalSize = reader.ReadInt64();
            var lastModifiedUtc = new DateTime(reader.ReadInt64(), DateTimeKind.Utc);
            var flags = (ItemFlags)reader.ReadInt32();
            builder.Add(new ItemRecord(id, parentId, name, sizeOnDisk, logicalSize, lastModifiedUtc, flags, fileId));
        }

        if (reader.BaseStream.Position != reader.BaseStream.Length)
        {
            return null;
        }

        // The builder leaves out Items whose parent never arrived; a sound Index has none.
        var tree = builder.Build();
        if (CountItems(tree.Root) != itemCount)
        {
            return null;
        }

        return (tree, new IndexHeader(indexKey, scanRootPath, scanKind, scannedAtUtc, journal, itemCount));
    }

    private static long CountItems(Item root)
    {
        long count = 0;
        var stack = new Stack<Item>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var item = stack.Pop();
            count++;
            if (item.Children is { } children)
            {
                foreach (var child in children)
                {
                    stack.Push(child);
                }
            }
        }

        return count;
    }

    /// <summary>Deletes Indexes and leftover <c>.tmp</c> files whose last save or load is more than <paramref name="age"/> ago.</summary>
    public void DeleteOlderThan(TimeSpan age)
    {
        var cutoff = Now - age;
        foreach (var file in EnumerateFiles())
        {
            var isIndexFile = file.Name.EndsWith(Extension, StringComparison.Ordinal)
                || file.Name.EndsWith(TempExtension, StringComparison.Ordinal);
            if (isIndexFile && file.LastWriteTimeUtc < cutoff)
            {
                TryDelete(file.FullName);
            }
        }
    }

    /// <summary>The IndexKey of the Index saved or loaded most recently; null when there are none.</summary>
    public string? GetMostRecent()
    {
        string? mostRecentKey = null;
        var mostRecentTime = DateTime.MinValue;
        foreach (var file in EnumerateFiles())
        {
            if (file.Name.EndsWith(Extension, StringComparison.Ordinal)
                && (mostRecentKey is null || file.LastWriteTimeUtc > mostRecentTime))
            {
                mostRecentKey = file.Name[..^Extension.Length];
                mostRecentTime = file.LastWriteTimeUtc;
            }
        }

        return mostRecentKey;
    }

    private IEnumerable<FileInfo> EnumerateFiles()
    {
        var folder = new DirectoryInfo(_folder);
        return folder.Exists ? folder.EnumerateFiles() : [];
    }

    private string PathFor(string indexKey)
    {
        if (indexKey.Length == 0 || Path.GetFileName(indexKey) != indexKey || indexKey.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException($"'{indexKey}' is not a valid IndexKey.", nameof(indexKey));
        }

        return Path.Combine(_folder, indexKey + Extension);
    }

    private DateTime Now => _timeProvider.GetUtcNow().UtcDateTime;

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>An <see cref="ItemTree"/>'s saved fields, copied by <see cref="IndexStore.Snapshot"/>, parents before children.</summary>
public sealed class IndexSnapshot
{
    internal IndexSnapshot(List<ItemRecord> records) => Records = records;

    internal List<ItemRecord> Records { get; }
}
