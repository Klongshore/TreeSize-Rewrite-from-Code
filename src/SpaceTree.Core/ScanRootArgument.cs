using System.Text;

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

    /// <summary>
    /// <c>--scan-root "&lt;path&gt;"</c> as one command line, quoted so Windows hands <paramref name="path"/> back
    /// unchanged: backslashes before a quote (including the closing one, as in <c>C:\</c>) are doubled.
    /// </summary>
    public static string Format(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var quoted = new StringBuilder(path.Length + 4).Append('"');
        var backslashes = 0;
        foreach (var c in path)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }

            // Backslashes are literal unless a quote follows; then each must be doubled and the quote escaped.
            quoted.Append('\\', c == '"' ? (backslashes * 2) + 1 : backslashes).Append(c);
            backslashes = 0;
        }

        quoted.Append('\\', backslashes * 2).Append('"');
        return $"{Name} {quoted}";
    }
}
