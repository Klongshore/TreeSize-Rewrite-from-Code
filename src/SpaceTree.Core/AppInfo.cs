using System.Reflection;

namespace SpaceTree.Core;

/// <summary>Product identity. The name is a working name, so it is written once, as the AppName MSBuild property in Directory.Build.props.</summary>
public static class AppInfo
{
    /// <summary>The product name, read from the AppName assembly metadata the build stamps on this assembly.</summary>
    public static string Name { get; } = ReadName();

    private static string ReadName()
    {
        var name = typeof(AppInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .SingleOrDefault(a => a.Key == "AppName")?.Value;
        return string.IsNullOrWhiteSpace(name)
            ? throw new InvalidOperationException("The AppName MSBuild property (Directory.Build.props) is missing or empty.")
            : name;
    }

    /// <summary>The version to show people: the informational version without build metadata (the "+commit" suffix).</summary>
    public static string DisplayVersion(string? informationalVersion)
    {
        if (string.IsNullOrEmpty(informationalVersion))
        {
            return "unknown";
        }

        var plus = informationalVersion.IndexOf('+', StringComparison.Ordinal);
        return plus < 0 ? informationalVersion : informationalVersion[..plus];
    }

    /// <summary>The About box text: name, version and .NET runtime, one per line.</summary>
    public static string AboutText(string? informationalVersion, string frameworkDescription) =>
        string.Join(Environment.NewLine, Name, "Version " + DisplayVersion(informationalVersion), frameworkDescription);
}
