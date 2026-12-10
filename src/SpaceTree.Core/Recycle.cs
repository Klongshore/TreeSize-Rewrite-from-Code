namespace SpaceTree.Core;

/// <summary>What happened to one path given to <see cref="IShellOperations.RecycleAsync"/>.</summary>
public enum RecycleOutcome
{
    /// <summary>Moved to the Recycle Bin.</summary>
    Recycled,

    /// <summary>Not touched, because it can't go to the Recycle Bin (too big, or no Recycle Bin on that drive).</summary>
    Refused,

    /// <summary>Windows tried and failed, e.g. the file is open in another program.</summary>
    Failed,
}

/// <summary>The result of Recycling one path; <see cref="Message"/> says why when it wasn't Recycled.</summary>
public sealed record RecycleResult(string Path, RecycleOutcome Outcome, string? Message);

/// <summary>Moves Items to the Recycle Bin. Never deletes anything permanently.</summary>
public interface IShellOperations
{
    /// <returns>One result per path given.</returns>
    Task<IReadOnlyList<RecycleResult>> RecycleAsync(IReadOnlyList<string> paths);
}

/// <summary>The questions and messages Recycle puts to the user.</summary>
public interface IUserPrompts
{
    /// <summary>Asks "Move N Items (size) to the Recycle Bin?"; true only if the user chose Recycle.</summary>
    bool ConfirmRecycle(IReadOnlyList<string> paths, long totalSizeOnDisk);

    /// <summary>Reports Items that were refused or failed.</summary>
    void ShowRecycleSummary(string message);
}
