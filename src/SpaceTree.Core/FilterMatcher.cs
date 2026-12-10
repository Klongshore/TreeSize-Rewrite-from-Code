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
    /// <summary>After this many names a wildcard is compiled: building the compiled form costs more than it saves on a small tree.</summary>
    private const int CompileAfter = 20_000;

    private Regex? _wildcard;
    private readonly TimeSpan _timeout;
    private int _checked;

    private FilterMatcher(string substring, Regex? wildcard, TimeSpan timeout)
    {
        _substring = substring;
        _wildcard = wildcard;
        _timeout = timeout;
    }

    /// <summary>The trimmed pattern this matcher was made from.</summary>
    public string Pattern => _substring;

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
            return new FilterMatcher(trimmed, null, regexTimeout);
        }

        var regex = new Regex(
            "^" + Regex.Escape(trimmed).Replace("\\*", ".*").Replace("\\?", ".") + "$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            regexTimeout);
        return new FilterMatcher(trimmed, regex, regexTimeout);
    }

    /// <summary>True when <paramref name="name"/> matches. A wildcard match that times out counts as no match.</summary>
    public bool IsMatch(string name)
    {
        if (_wildcard is null)
        {
            return name.Contains(_substring, StringComparison.OrdinalIgnoreCase);
        }

        if (++_checked == CompileAfter)
        {
            _wildcard = new Regex(_wildcard.ToString(), _wildcard.Options | RegexOptions.Compiled, _timeout);
        }

        try
        {
            return _wildcard.IsMatch(name);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
