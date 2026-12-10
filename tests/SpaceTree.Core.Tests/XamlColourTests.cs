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
    [DataRow("<TextBlock Foreground=\"{x:Static Brushes.Black}\" />")]
    [DataRow("<TextBlock Foreground=\"{StaticResource TextFillColorPrimaryBrush}\" />")]
    [DataRow("<SolidColorBrush>Red</SolidColorBrush>")]
    [DataRow("<Color>#FF0000</Color>")]
    [DataRow("<Border><Border.Background>Red</Border.Background></Border>")]
    [DataRow("<Style><Setter Property=\"Foreground\"><Setter.Value>Red</Setter.Value></Setter></Style>")]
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
    [DataRow("<TextBlock Text=\"#100\" />")]
    [DataRow("<Border Background=\"{TemplateBinding Background}\" />")]
    [DataRow("<Border Background=\"{Binding Brush}\" />")]
    [DataRow("<Border><Border.Background><SolidColorBrush Color=\"{DynamicResource SystemAccentColor}\" /></Border.Background></Border>")]
    public void given_xaml_using_theme_resources_when_searched_then_nothing_is_found(string xaml)
    {
        Assert.AreEqual(0, HardCodedColours(XDocument.Parse(xaml)).Count());
    }

    private static IEnumerable<string> AppXamlFiles()
    {
        var appDir = Path.Combine(RepoRoot.Path, "src", "SpaceTree.App");
        var sep = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(appDir, "*.xaml", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{sep}obj{sep}") && !file.Contains($"{sep}bin{sep}"));
    }

    /// <summary>
    /// Colour properties set to anything but a live theme resource, a binding or Transparent: in attributes,
    /// Setters, property elements (<c>&lt;Border.Background&gt;Red&lt;/Border.Background&gt;</c>) and
    /// Color/SolidColorBrush element text.
    /// </summary>
    private static IEnumerable<string> HardCodedColours(XDocument doc)
    {
        foreach (var element in doc.Descendants())
        {
            var elementName = element.Name.LocalName;
            foreach (var attribute in element.Attributes())
            {
                var name = attribute.Name.LocalName;
                if (IsColourProperty(name) && !IsThemeSafe(attribute.Value))
                {
                    yield return $"<{elementName} {name}=\"{attribute.Value}\">";
                }
            }

            if (elementName == "Setter"
                && element.Attribute("Property")?.Value is { } property
                && IsColourProperty(property)
                && element.Attribute("Value")?.Value is { } value
                && !IsThemeSafe(value))
            {
                yield return $"<Setter Property=\"{property}\" Value=\"{value}\">";
            }

            var colourText = !element.HasElements && !string.IsNullOrWhiteSpace(element.Value)
                && (elementName is "Color" or "SolidColorBrush"
                    || (elementName.Contains('.') && IsColourProperty(elementName))
                    || (elementName == "Setter.Value" && element.Parent?.Attribute("Property")?.Value is { } setterProperty && IsColourProperty(setterProperty)));
            if (colourText && !IsThemeSafe(element.Value))
            {
                yield return $"<{elementName}>{element.Value.Trim()}</{elementName}>";
            }
        }
    }

    private static bool IsColourProperty(string name)
    {
        var property = name[(name.LastIndexOf('.') + 1)..];
        return property is "Color" or "Fill" or "Stroke" or "Background" or "Foreground"
            || property.EndsWith("Brush", StringComparison.Ordinal);
    }

    /// <summary>
    /// Values that follow a live app mode change: DynamicResource, a binding (the source decides), or Transparent,
    /// which has no colour. StaticResource and x:Static don't update, so they count as hard-coded.
    /// </summary>
    private static bool IsThemeSafe(string value) =>
        ThemeSafe().IsMatch(value) || value.Trim() == "Transparent";

    [GeneratedRegex(@"^\s*\{\s*(DynamicResource|Binding|TemplateBinding)\b")]
    private static partial Regex ThemeSafe();
}
