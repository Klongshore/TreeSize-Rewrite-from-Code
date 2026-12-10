namespace SpaceTree.Core;

/// <summary>What happened to one path given to <see cref="IShellOperations.RecycleAsync"/> or <see cref="IShellOperations.DeletePermanentlyAsync"/>.</summary>
public enum RecycleOutcome
{
    /// <summary>Moved to the Recycle Bin.</summary>
    Recycled,

    /// <summary>Not touched, because it can't go to the Recycle Bin (too big, or no Recycle Bin on that drive).</summary>
    Refused,

    /// <summary>Removed for good by Permanent Delete (<see cref="IShellOperations.DeletePermanentlyAsync"/>).</summary>
    Deleted,

    /// <summary>Windows tried and failed, e.g. the file is open in another program.</summary>
    Failed,
}

/// <summary>The result of Recycling one path; <see cref="Message"/> says why when it wasn't Recycled.</summary>
public sealed record RecycleResult(string Path, RecycleOutcome Outcome, string? Message);

/// <summary>Removes Items: Recycle moves them to the Recycle Bin, Permanent Delete removes them for good.</summary>
public interface IShellOperations
{
    /// <returns>One result per path given.</returns>
    Task<IReadOnlyList<RecycleResult>> RecycleAsync(IReadOnlyList<string> paths);

    /// <summary>Deletes without the Recycle Bin. A junction or symbolic link is removed, not its target.</summary>
    /// <returns>One result per path given: <see cref="RecycleOutcome.Deleted"/> or <see cref="RecycleOutcome.Failed"/>.</returns>
    Task<IReadOnlyList<RecycleResult>> DeletePermanentlyAsync(IReadOnlyList<string> paths);
}

/// <summary>The questions and messages Recycle puts to the user.</summary>
public interface IUserPrompts
{
    /// <summary>Asks "Move N Items (size) to the Recycle Bin?"; true only if the user chose Recycle.</summary>
    bool ConfirmRecycle(IReadOnlyList<string> paths, long totalSizeOnDisk);

    /// <summary>Reports Items that were refused or failed; <paramref name="refusedCount"/> Items were refused by the Recycle Bin.</summary>
    RecycleSummaryChoice ShowRecycleSummary(string message, int refusedCount);

    /// <summary>Asks "Permanently delete N Items (size)? This can't be undone."; true only if the user chose Delete.</summary>
    bool ConfirmPermanentDelete(IReadOnlyList<string> paths, long totalSizeOnDisk);

    /// <summary>Reports the result of a Permanent Delete.</summary>
    void ShowSummary(string message);
}

/// <summary>What the user chose in the Recycle summary.</summary>
public enum RecycleSummaryChoice
{
    Close,

    /// <summary>Permanently delete the Items the Recycle Bin refused.</summary>
    DeleteRefusedPermanently,
}
