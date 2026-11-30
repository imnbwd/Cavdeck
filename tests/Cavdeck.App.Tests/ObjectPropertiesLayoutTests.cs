using System.Xml.Linq;
using Xunit;

namespace Cavdeck.App.Tests;

public sealed class ObjectPropertiesLayoutTests
{
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void Only_facts_scroll_and_navigation_and_actions_remain_fixed()
    {
        var view = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "CavdeckObjectPropertiesView.xaml"));
        var scroll = Assert.Single(view.Descendants(Wpf + "ScrollViewer"));
        Assert.Equal("FactsScroll", (string?)scroll.Attribute(Xaml + "Name"));
        Assert.Contains(scroll.Descendants(), e => (string?)e.Attribute(Xaml + "Name") == "Facts");
        foreach (var name in new[] { "GeneralButton", "MetadataButton", "ReloadButton", "EditButton", "CopyButton" })
        {
            var control = Assert.Single(view.Descendants().Where(e => (string?)e.Attribute(Xaml + "Name") == name));
            Assert.DoesNotContain(scroll, control.Ancestors());
        }
        Assert.Contains(view.Descendants(Wpf + "ResourceDictionary"), e => (string?)e.Attribute("Source") == "FileGlyph.xaml");
    }

    [Fact]
    public void Ordinary_dialog_default_scroll_limit_is_preserved()
    {
        var view = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "CavdeckAppDialog.xaml"));
        Assert.Equal("440", (string?)view.Root!.Attribute("Width"));
        Assert.Equal("NoResize", (string?)view.Root.Attribute("ResizeMode"));
        var scroll = Assert.Single(view.Descendants(Wpf + "ScrollViewer"));
        Assert.Equal("360", (string?)scroll.Attribute("MaxHeight"));
        Assert.Contains(view.Descendants(Wpf + "ContentControl"), e => (string?)e.Attribute(Xaml + "Name") == "FixedBodyHost");
    }
}
