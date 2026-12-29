using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Webignite.Phone.Tests;

/// <summary>Android can't read the phone's palette, so the widgets have its colours written out again: these must be the same.</summary>
public class WidgetColoursTests
{
    private static string Root([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    [Theory]
    [InlineData("Light", "values")]
    [InlineData("Dark", "values-night")]
    public void The_widgets_colours_are_the_palettes(string look, string folder)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var palette = XDocument.Load(Path.Combine(Root(), "src", "Webignite.Phone", "Styles", "Palette.axaml")).Descendants()
            .Single(e => e.Name.LocalName == "ResourceDictionary" && (string?)e.Attribute(x + "Key") == look).Elements()
            .Where(e => e.Name.LocalName == "SolidColorBrush").ToDictionary(e => (string)e.Attribute(x + "Key")!, e => (string)e.Attribute("Color")!);
        var colours = XDocument.Load(Path.Combine(Root(), "src", "Webignite.Phone.Android", "Resources", folder, "widget_colours.xml")).Root!.Elements().ToList();
        Assert.NotEmpty(colours);
        Assert.All(colours, c =>
        {
            var name = string.Concat(((string)c.Attribute("name")!)["ignis_".Length..].Split('_').Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
            Assert.Equal(palette[name], c.Value);
        });
    }
}
