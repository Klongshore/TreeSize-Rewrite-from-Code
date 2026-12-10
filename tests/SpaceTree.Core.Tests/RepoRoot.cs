namespace SpaceTree.Core.Tests;

/// <summary>Finds the repository root (the folder holding the .slnx) from the test's output folder.</summary>
internal static class RepoRoot
{
    public static string Path { get; } = Find();

    private static string Find()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (dir.GetFiles("*.slnx").Length > 0)
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("No .slnx found above " + AppContext.BaseDirectory);
    }
}
