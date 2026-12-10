using System.Text.RegularExpressions;

namespace SpaceTree.Core;

/// <summary>
/// Decides whether an Item's name matches a Filter pattern: a plain substring, or a whole-name wildcard when the pattern has
/// <c>*</c> (any run of characters) or <c>?</c> (any one character). Case is ignored; only names are matched, never paths.
/// </summary>
public sealed class FilterMatcher
{
    /// <summary>How long one wildcard match may take before the name counts as not matching.</summary>
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(100);

    private readonly string _substring;
    private enum Shape
    {
        Substring,
        Prefix,
        Suffix,
        Regex,
    }

    private readonly Shape _shape;
    private readonly Regex? _wildcard;

    private FilterMatcher(string pattern, string text, Shape shape, Regex? wildcard)
    {
        Pattern = pattern;
        _substring = text;
        _shape = shape;
        _wildcard = wildcard;
    }

    /// <summary>The trimmed pattern this matcher was made from.</summary>
    public string Pattern { get; }

    /// <summary>A matcher for <paramref name="pattern"/>; null when it is null, empty or only white space.</summary>
    public static FilterMatcher? Create(string? pattern) => Create(pattern, RegexTimeout);

    internal static FilterMatcher? Create(string? pattern, TimeSpan regexTimeout)
    {
        var trimmed = pattern?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (trimmed.AsSpan().IndexOfAny('*', '?') < 0)
        {
            return new FilterMatcher(trimmed, trimmed, Shape.Substring, null);
        }

        // "*.bin", "report*" and "*mid*" are by far the commonest wildcards: plain string tests, much quicker than a regex
        // over a million names, with the same result.
        var body = trimmed.Trim('*');
        if (body.Length > 0 && body.AsSpan().IndexOfAny('*', '?') < 0)
        {
            var star = (trimmed[0] == '*', trimmed[^1] == '*');
            switch (star)
            {
                case (true, true):
                    return new FilterMatcher(trimmed, body, Shape.Substring, null);
                case (true, false):
                    return new FilterMatcher(trimmed, body, Shape.Suffix, null);
                case (false, true):
                    return new FilterMatcher(trimmed, body, Shape.Prefix, null);
            }
        }

        var regex = new Regex(
            "^" + Regex.Escape(trimmed).Replace("\\*", ".*").Replace("\\?", ".") + "$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            regexTimeout);
        return new FilterMatcher(trimmed, trimmed, Shape.Regex, regex);
    }

    /// <summary>True when <paramref name="name"/> matches. A wildcard match that times out counts as no match.</summary>
    public bool IsMatch(string name)
    {
        switch (_shape)
        {
            case Shape.Substring:
                return name.Contains(_substring, StringComparison.OrdinalIgnoreCase);
            case Shape.Prefix:
                return name.StartsWith(_substring, StringComparison.OrdinalIgnoreCase);
            case Shape.Suffix:
                return name.EndsWith(_substring, StringComparison.OrdinalIgnoreCase);
        }

        try
        {
            return _wildcard!.IsMatch(name);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
