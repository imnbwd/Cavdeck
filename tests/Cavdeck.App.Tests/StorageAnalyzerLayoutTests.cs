using System.Xml.Linq;
using Xunit;

namespace Cavdeck.App.Tests;

public sealed class StorageAnalyzerLayoutTests
{
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static XDocument Window() =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "CavdeckStorageAnalyzerWindow.xaml"));

    [Fact]
    public void Distribution_progress_is_one_way_and_indeterminate_scan_does_not_invent_a_percentage()
    {
        var bars = Window().Descendants(Wpf + "ProgressBar").ToArray();
        Assert.Equal(2, bars.Length);
        var distribution = Assert.Single(bars.Where(b => b.Attribute("Value") is not null));
        Assert.Equal("{Binding Share, Mode=OneWay}", (string?)distribution.Attribute("Value"));
        Assert.All(bars, b => Assert.Equal("{StaticResource ThemedProgressBar}", (string?)b.Attribute("Style")));
        var scanner = Assert.Single(bars.Where(b => (string?)b.Attribute(Xaml + "Name") == "ScanProgress"));
        Assert.Equal("True", (string?)scanner.Attribute("IsIndeterminate"));
        Assert.Null(scanner.Attribute("Value"));
    }

    [Fact]
    public void Analysis_is_read_only_and_has_explicit_navigation_and_export_actions()
    {
        var view = Window();
        Assert.Contains(view.Descendants(Wpf + "Setter"), e =>
            (string?)e.Attribute("Property") == "IsReadOnly" && (string?)e.Attribute("Value") == "True");
        Assert.Contains(view.Descendants(Wpf + "Setter"), e =>
            (string?)e.Attribute("Property") == "EnableRowVirtualization" && (string?)e.Attribute("Value") == "True");
        foreach (var name in new[] { "OpenButton", "ExportButton", "CopyPathButton", "StopButton" })
            Assert.Contains(view.Descendants(Wpf + "Button"), e => (string?)e.Attribute(Xaml + "Name") == name);
        Assert.DoesNotContain(view.Descendants(Wpf + "Button"), e =>
            ((string?)e.Attribute("Click"))?.Contains("Delete", StringComparison.OrdinalIgnoreCase) == true);
    }
}
