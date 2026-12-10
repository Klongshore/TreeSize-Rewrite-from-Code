namespace SpaceTree.Core;

/// <summary>Reads <c>--scan-root "&lt;path&gt;"</c> from the command line; used by "Restart as administrator".</summary>
public static class ScanRootArgument
{
    public const string Name = "--scan-root";

    /// <summary>The path after <c>--scan-root</c>, or null when the argument is missing or has no path.</summary>
    public static string? Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (string.Equals(args[i], Name, StringComparison.OrdinalIgnoreCase))
            {
                return string.IsNullOrWhiteSpace(args[i + 1]) ? null : args[i + 1];
            }
        }

        return null;
    }
}
