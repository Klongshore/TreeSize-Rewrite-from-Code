using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SpaceTree.Core.Tests;

/// <summary>
/// The App follows the Windows light/dark app mode through the Fluent theme, so every colour in
/// its XAML must come from a theme resource. These tests read the App's XAML files as text, so they
/// run on any OS.
/// </summary>
[TestClass]
public sealed partial class XamlColourTests
{
    [TestMethod]
    public void given_app_xaml_files_when_searched_then_no_hard_coded_colours_remain()
    {
        var offenders = AppXamlFiles()
            .SelectMany(file => HardCodedColours(XDocument.Load(file))
                .Select(found => $"{Path.GetFileName(file)}: {found}"))
            .ToList();

        Assert.AreEqual(0, offenders.Count,
            "Use DynamicResource theme brushes instead of:" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    [TestMethod]
    public void given_the_app_folder_when_searched_then_its_xaml_files_are_found()
    {
        Assert.IsTrue(AppXamlFiles().Any(file => Path.GetFileName(file) == "App.xaml"));
    }

    [TestMethod]
    [DataRow("<Border Background=\"#FF0000\" />")]
    [DataRow("<Border Background=\"Red\" />")]
    [DataRow("<TextBlock Foreground=\"Gray\" />")]
    [DataRow("<SolidColorBrush Color=\"White\" />")]
    [DataRow("<Rectangle Fill=\"#80FFFFFF\" />")]
    [DataRow("<Border BorderBrush=\"Black\" />")]
    [DataRow("<Style><Setter Property=\"BorderBrush\" Value=\"Black\" /></Style>")]
    [DataRow("<Style><Setter Property=\"Background\" Value=\"#fff\" /></Style>")]
    [DataRow("<TextBlock Tag=\"#fff\" />")]
    public void given_xaml_with_a_literal_colour_when_searched_then_it_is_found(string xaml)
    {
        Assert.AreEqual(1, HardCodedColours(XDocument.Parse(xaml)).Count());
    }

    [TestMethod]
    [DataRow("<Border Background=\"{DynamicResource CardBackgroundFillColorDefaultBrush}\" />")]
    [DataRow("<Border Background=\"Transparent\" />")]
    [DataRow("<Style><Setter Property=\"Foreground\" Value=\"{DynamicResource TextFillColorSecondaryBrush}\" /></Style>")]
    [DataRow("<Style><Setter Property=\"Margin\" Value=\"0,0,6,0\" /></Style>")]
    [DataRow("<Button Content=\"Scan Volume\" Padding=\"12,4\" />")]
    public void given_xaml_using_theme_resources_when_searched_then_nothing_is_found(string xaml)
    {
        Assert.AreEqual(0, HardCodedColours(XDocument.Parse(xaml)).Count());
    }

    private static IEnumerable<string> AppXamlFiles()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SpaceTree.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.IsNotNull(dir, "Repository root (SpaceTree.slnx) not found above the test output folder.");
        var appDir = Path.Combine(dir.FullName, "src", "SpaceTree.App");
        var sep = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(appDir, "*.xaml", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{sep}obj{sep}") && !file.Contains($"{sep}bin{sep}"));
    }

    /// <summary>Attribute values, and Setter values of colour properties, that are literal colours.</summary>
    private static IEnumerable<string> HardCodedColours(XDocument doc)
    {
        foreach (var element in doc.Descendants())
        {
            foreach (var attribute in element.Attributes())
            {
                var name = attribute.Name.LocalName;
                if (HexColour().IsMatch(attribute.Value) || (IsColourProperty(name) && IsLiteral(attribute.Value)))
                {
                    yield return $"<{element.Name.LocalName} {name}=\"{attribute.Value}\">";
                }
            }

            if (element.Name.LocalName == "Setter"
                && element.Attribute("Property")?.Value is { } property
                && IsColourProperty(property)
                && element.Attribute("Value")?.Value is { } value
                && IsLiteral(value)
                && !HexColour().IsMatch(value))
            {
                yield return $"<Setter Property=\"{property}\" Value=\"{value}\">";
            }
        }
    }

    private static bool IsColourProperty(string name)
    {
        var property = name[(name.LastIndexOf('.') + 1)..];
        return property is "Color" or "Fill" or "Stroke" or "Background" or "Foreground"
            || property.EndsWith("Brush", StringComparison.Ordinal);
    }

    /// <summary>A value that isn't a markup extension. Transparent has no colour, so it reads in both modes.</summary>
    private static bool IsLiteral(string value) =>
        !value.TrimStart().StartsWith('{') && value.Trim() != "Transparent";

    [GeneratedRegex(@"^\s*#[0-9A-Fa-f]{3,8}\s*$")]
    private static partial Regex HexColour();
}
