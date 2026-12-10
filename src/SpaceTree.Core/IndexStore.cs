using System.Diagnostics.CodeAnalysis;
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
    private const int Version = 1;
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
    public void Save(ItemTree tree, IndexHeader header)
    {
        var path = PathFor(header.IndexKey);
        var tempPath = Path.ChangeExtension(path, TempExtension);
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
                var count = WriteItems(writer, tree.Root);
                writer.Flush();
                stream.Position = countPosition;
                writer.Write(count);
            }

            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }

        Touch(path);
    }

    /// <summary>Writes every Item depth-first from <paramref name="root"/>, parents before children.</summary>
    private static long WriteItems(BinaryWriter writer, Item root)
    {
        long count = 0;
        var stack = new Stack<Item>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var item = stack.Pop();
            writer.Write(item.Id);
            writer.Write(item.Parent?.Id ?? 0UL);
            writer.Write(item.FileId);
            writer.Write(item.Name);
            writer.Write(item.OwnSizeOnDisk);
            writer.Write(item.OwnLogicalSize);
            writer.Write(item.LastModifiedUtc.Ticks);
            writer.Write((int)item.Flags);
            count++;

            if (item.Children is { } children)
            {
                for (var i = children.Count - 1; i >= 0; i--)
                {
                    stack.Push(children[i]);
                }
            }
        }

        return count;
    }

    /// <summary>
    /// Loads the Index for <paramref name="indexKey"/> and marks it as just used.
    /// A file that can't be read (bad magic, unknown version, truncated or otherwise corrupt) is deleted.
    /// Never throws.
    /// </summary>
    /// <returns>False when there is no readable Index for the key.</returns>
    public bool TryLoad(string indexKey, [NotNullWhen(true)] out ItemTree? tree, [NotNullWhen(true)] out IndexHeader? header)
    {
        tree = null;
        header = null;
        string path;
        try
        {
            path = PathFor(indexKey);
            if (!File.Exists(path))
            {
                return false;
            }
        }
        catch (Exception)
        {
            return false;
        }

        try
        {
            (ItemTree Tree, IndexHeader Header)? loaded;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize))
            using (var reader = new BinaryReader(stream, Encoding.UTF8))
            {
                loaded = Read(reader);
            }

            if (loaded is { } result)
            {
                Touch(path);
                (tree, header) = result;
                return true;
            }
        }
        catch (Exception)
        {
            // Truncated or corrupt: treated like bad magic below.
        }

        tree = null;
        header = null;
        TryDelete(path);
        return false;
    }

    /// <summary>Reads a whole Index; null when the magic, version or header values are wrong.</summary>
    /// <exception cref="EndOfStreamException">The file is truncated.</exception>
    private static (ItemTree Tree, IndexHeader Header)? Read(BinaryReader reader)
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
        if (!Enum.IsDefined(scanKind))
        {
            return null;
        }

        var scannedAtUtc = new DateTime(reader.ReadInt64(), DateTimeKind.Utc);
        JournalPosition? journal = reader.ReadBoolean() ? new JournalPosition(reader.ReadUInt64(), reader.ReadInt64()) : null;
        var itemCount = reader.ReadInt64();
        if (itemCount < 1)
        {
            return null;
        }

        var builder = new ItemTreeBuilder();
        for (long i = 0; i < itemCount; i++)
        {
            var id = reader.ReadUInt64();
            var parentId = reader.ReadUInt64();
            var fileId = reader.ReadUInt64();
            var name = reader.ReadString();
            var sizeOnDisk = reader.ReadInt64();
            var logicalSize = reader.ReadInt64();
            var lastModifiedUtc = new DateTime(reader.ReadInt64(), DateTimeKind.Utc);
            var flags = (ItemFlags)reader.ReadInt32();
            builder.Add(new ItemRecord(id, parentId, name, sizeOnDisk, logicalSize, lastModifiedUtc, flags, fileId));
        }

        return (builder.Build(), new IndexHeader(indexKey, scanRootPath, scanKind, scannedAtUtc, journal, itemCount));
    }

    /// <summary>Deletes Indexes and leftover <c>.tmp</c> files whose last save or load is more than <paramref name="age"/> ago.</summary>
    public void DeleteOlderThan(TimeSpan age)
    {
        var cutoff = _timeProvider.GetUtcNow().UtcDateTime - age;
        foreach (var file in new DirectoryInfo(_folder).EnumerateFiles())
        {
            var isIndexFile = file.Name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)
                || file.Name.EndsWith(TempExtension, StringComparison.OrdinalIgnoreCase);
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
        foreach (var file in new DirectoryInfo(_folder).EnumerateFiles())
        {
            if (file.Name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)
                && (mostRecentKey is null || file.LastWriteTimeUtc > mostRecentTime))
            {
                mostRecentKey = file.Name[..^Extension.Length];
                mostRecentTime = file.LastWriteTimeUtc;
            }
        }

        return mostRecentKey;
    }

    private string PathFor(string indexKey)
    {
        if (indexKey.Length == 0 || Path.GetFileName(indexKey) != indexKey || indexKey.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException($"'{indexKey}' is not a valid IndexKey.", nameof(indexKey));
        }

        return Path.Combine(_folder, indexKey + Extension);
    }

    private void Touch(string path) => File.SetLastWriteTimeUtc(path, _timeProvider.GetUtcNow().UtcDateTime);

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
