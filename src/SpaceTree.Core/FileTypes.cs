namespace SpaceTree.Core;

/// <summary>File Types: files grouped by extension, ignoring case.</summary>
public static class FileTypes
{
    /// <summary>The File Type of a file name: its last extension without the dot, lower case; empty when there is none.</summary>
    public static string KeyOf(string fileName)
    {
        var ext = Path.GetExtension(fileName);
        return ext.Length <= 1 ? "" : ext[1..].ToLowerInvariant();
    }

    /// <summary>The extension of <paramref name="fileName"/> without the dot, as written (case kept); empty when there is none.</summary>
    internal static ReadOnlySpan<char> ExtensionOf(ReadOnlySpan<char> fileName)
    {
        var ext = Path.GetExtension(fileName);
        return ext.Length <= 1 ? default : ext[1..];
    }

    /// <summary>"(no extension)" for the empty key, else the key with a leading dot.</summary>
    public static string Display(string key) => key.Length == 0 ? "(no extension)" : "." + key;
}
