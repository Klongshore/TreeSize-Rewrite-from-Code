namespace SpaceTree.Core.Export;

/// <summary>CSV text rules: fields are quoted only when they have to be, lines end in CRLF.</summary>
public static class Csv
{
    public const string LineEnd = "\r\n";

    /// <summary>The value, in quotes (with inner quotes doubled) when it contains a comma, quote, CR or LF.</summary>
    public static string Field(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.AsSpan().IndexOfAny(",\"\r\n") < 0
            ? value
            : "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    /// <summary>The fields, already quoted by the caller, joined with commas.</summary>
    public static string Line(IEnumerable<string> fields) => string.Join(',', fields);
}
