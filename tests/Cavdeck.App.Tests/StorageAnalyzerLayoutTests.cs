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
    public void P1_views_use_native_theme_resources_and_expose_filter_and_history_navigation()
    {
        var view = Window();
        var names = view.Descendants().Select(e => (string?)e.Attribute(Xaml + "Name")).ToArray();
        foreach (var name in new[] { "MapTab", "MapCanvas", "BreakdownTab", "SizeRangeGrid", "AgeRangeGrid", "FilterInput", "ClearFilterButton", "BackButton" })
            Assert.Contains(name, names);
        var map = Assert.Single(view.Descendants(Wpf + "Canvas"));
        Assert.Equal("True", (string?)map.Attribute("ClipToBounds"));
        Assert.Equal("{DynamicResource SurfaceMutedBrush}", (string?)map.Attribute("Background"));
        Assert.All(view.Descendants(Wpf + "DataGrid"), grid =>
            Assert.Equal("{StaticResource AnalysisGrid}", (string?)grid.Attribute("Style")));
    }

    [Fact]
    public void Polish_uses_opt_in_grid_and_contextual_inline_filter()
    {
        var view = Window();
        XElement Named(string name) => Assert.Single(view.Descendants().Where(e => (string?)e.Attribute(Xaml + "Name") == name));
        var style = Assert.Single(view.Descendants(Wpf + "Style").Where(e => (string?)e.Attribute(Xaml + "Key") == "AnalysisGrid"));
        Assert.Equal("{StaticResource ViewportFitDataGrid}", (string?)style.Attribute("BasedOn"));
        Assert.Equal(Named("HeaderLayout"), Named("HeaderActions").Parent);
        Assert.Equal(Named("MetricButtons").Parent, Named("OverviewTab").Parent!.Parent);
        Assert.Equal(Named("FilterPanel"), Named("ClearFilterButton").Parent);
        Assert.Equal("Collapsed", (string?)Named("ClearFilterButton").Attribute("Visibility"));
        Assert.Equal("Filter_KeyDown", (string?)Named("FilterInput").Attribute("PreviewKeyDown"));
        foreach (var name in new[] { "FolderValueColumn", "TypeValueColumn", "SizeRangeValueColumn", "AgeRangeValueColumn", "FileSizeColumn" })
        {
            Assert.Equal("{StaticResource AnalysisNumericText}", (string?)Named(name).Attribute("ElementStyle"));
            Assert.Equal("{StaticResource AnalysisNumericHeader}", (string?)Named(name).Attribute("HeaderStyle"));
        }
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
