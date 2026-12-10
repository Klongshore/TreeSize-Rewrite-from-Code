using SpaceTree.Core;

namespace SpaceTree.Scanners;

/// <summary>
/// The change journal and MFT records of one NTFS Volume, opened raw (needs administrator rights): what a Catch-up reads.
/// </summary>
public sealed class NtfsChangeJournal : IChangeJournal
{
    private readonly NtfsVolumeReader _volume;
    private readonly UsnJournalReader _journal;
    private readonly FileStateReader _states;

    private NtfsChangeJournal(NtfsVolumeReader volume)
    {
        _volume = volume;
        _journal = new UsnJournalReader(volume.Handle);
        _states = new FileStateReader(volume.Handle, volume.Data);
    }

    /// <summary>Opens the Volume.</summary>
    /// <returns>Null when the Volume can't be opened raw (not a drive letter, not NTFS, not administrator).</returns>
    public static NtfsChangeJournal? TryOpen(VolumeInfo volume)
    {
        ArgumentNullException.ThrowIfNull(volume);
        try
        {
            return new NtfsChangeJournal(NtfsVolumeReader.Open(volume.RootPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Whether the last MFT record read still needed its fixups applied (see <see cref="FileStateReader"/>); null before any.</summary>
    internal bool? LastRecordNeededFixups => _states.LastRecordNeededFixups;

    public JournalInfo? Query() => _journal.Query();

    public JournalChanges? ReadChanges(JournalPosition from, long untilUsn)
    {
        ArgumentNullException.ThrowIfNull(from);
        return _journal.ReadChanges(from, untilUsn);
    }

    public IReadOnlyList<FileState> ReadStates(IReadOnlyList<ulong> fileIds)
    {
        ArgumentNullException.ThrowIfNull(fileIds);
        return _states.Read(fileIds);
    }

    public void Dispose() => _volume.Dispose();
}
