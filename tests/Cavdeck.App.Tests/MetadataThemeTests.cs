using System.Xml.Linq;
using Xunit;

namespace Cavdeck.App.Tests;

public sealed class MetadataThemeTests
{
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static XDocument Read(string name) =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, name));

    [Theory]
    [InlineData("CavdeckObjectPropertiesView.xaml")]
    [InlineData("CavdeckFolderPropertiesView.xaml")]
    public void Property_loading_uses_shared_progress_style(string name)
    {
        var bar = Assert.Single(Read(name).Descendants(Wpf + "ProgressBar"));
        Assert.Equal("{StaticResource ThemedLoadingProgressBar}", (string?)bar.Attribute("Style"));
    }

    [Fact]
    public void Shared_progress_has_native_parts_and_themed_indicator()
    {
        var style = FindStyle("ThemedLoadingProgressBar");
        foreach (var name in new[] { "PART_Track", "PART_Indicator", "BusyIndicator" })
            Assert.Contains(style.Descendants(), e => (string?)e.Attribute(Xaml + "Name") == name);
        Assert.Equal("{StaticResource ThemedProgressBar}", (string?)style.Attribute("BasedOn"));
        var palette = FindStyle("ThemedProgressBar");
        Assert.Contains(palette.Descendants(Wpf + "Setter"), e => (string?)e.Attribute("Value") == "{DynamicResource AccentBrush}");
        Assert.Null(palette.Descendants(Wpf + "ControlTemplate").FirstOrDefault());
        Assert.Contains(style.Descendants(Wpf + "RemoveStoryboard"), e => (string?)e.Attribute("BeginStoryboardName") == "BusyPulse");
    }

    [Fact]
    public void Property_text_has_no_input_inset_and_aligns_first_lines()
    {
        var style = FindStyle("PropertyText");
        foreach (var name in new[] { "MinHeight", "Padding", "BorderThickness" })
            Assert.Contains(style.Elements(Wpf + "Setter"), e =>
                (string?)e.Attribute("Property") == name && (string?)e.Attribute("Value") == "0");
        Assert.Contains(style.Elements(Wpf + "Setter"), e =>
            (string?)e.Attribute("Property") == "VerticalContentAlignment" && (string?)e.Attribute("Value") == "Top");
    }

    [Fact]
    public void Expander_uses_shared_disclosure_and_keyboard_focus()
    {
        Assert.Contains(FindStyle("ThemedExpander").Descendants(Wpf + "ToggleButton"),
            e => (string?)e.Attribute("Style") == "{StaticResource DisclosureHeader}");
        Assert.Contains(FindStyle("DisclosureHeader").Descendants(Wpf + "Setter"),
            e => (string?)e.Attribute("Value") == "{DynamicResource FocusBorderBrush}");
    }

    private static XElement FindStyle(string key) =>
        Assert.Single(Read("CavdeckInputs.xaml").Descendants(Wpf + "Style")
            .Where(e => (string?)e.Attribute(Xaml + "Key") == key));
}
