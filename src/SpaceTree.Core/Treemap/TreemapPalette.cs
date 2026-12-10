namespace SpaceTree.Core.Treemap;

/// <summary>Which File Types get their own colour in a Treemap, and the colours. The only place colours are written as values.</summary>
public static class TreemapPalette
{
    /// <summary>The colours of the biggest File Types, biggest first, as #RRGGBB.</summary>
    public static readonly string[] Colours =
    [
        "#4E79A7", "#F28E2B", "#E15759", "#76B7B2", "#59A14F", "#EDC948",
        "#B07AA1", "#FF9DA7", "#9C755F", "#BAB0AC", "#2F4B7C", "#A05195",
    ];

    /// <summary>Every other File Type.</summary>
    public const string OtherColour = "#8C8C8C";

    /// <summary>The keys of the <paramref name="count"/> File Types with the most Size on Disk below <paramref name="root"/>, biggest first.</summary>
    public static IReadOnlyList<string> TopTypes(Item root, int count = 12)
    {
        ArgumentNullException.ThrowIfNull(root);
        return FileTypeTotals.Ranked(FileTypeTotals.Sum(root)).Take(count).Select(t => t.Key).ToList();
    }

    /// <summary>The colour of a File Type: its place in <paramref name="topTypes"/> picks one of <see cref="Colours"/>, else <see cref="OtherColour"/>.</summary>
    public static string ColourOf(string? key, IReadOnlyList<string> topTypes)
    {
        for (var i = 0; key is not null && i < topTypes.Count && i < Colours.Length; i++)
        {
            if (topTypes[i] == key)
            {
                return Colours[i];
            }
        }

        return OtherColour;
    }
}
