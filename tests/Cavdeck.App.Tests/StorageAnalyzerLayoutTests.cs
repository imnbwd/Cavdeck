using System.Xml.Linq;
using Cavdeck.App.Features.StorageAnalysis;
using Cavdeck.Application.Analysis;
using Xunit;

namespace Cavdeck.App.Tests;

public sealed class StorageAnalyzerLayoutTests
{
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static XDocument Window() =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "CavdeckStorageAnalyzerWindow.xaml"));

    [Theory]
    [InlineData(AnalysisStatus.Ready, false, false, false, false, true)]
    [InlineData(AnalysisStatus.Ready, true, false, false, false, false)] // cached report
    [InlineData(AnalysisStatus.Ready, false, true, false, false, false)] // scan starting
    [InlineData(AnalysisStatus.Ready, false, false, true, false, false)] // automatic folder scan pending
    [InlineData(AnalysisStatus.Ready, false, false, false, true, false)]
    [InlineData(AnalysisStatus.Scanning, false, true, false, false, false)]
    [InlineData(AnalysisStatus.Completed, true, false, false, false, false)]
    [InlineData(AnalysisStatus.LimitReached, true, false, false, false, false)]
    [InlineData(AnalysisStatus.Cancelled, true, false, false, false, false)]
    [InlineData(AnalysisStatus.Failed, true, false, false, true, false)]
    public void Ready_state_only_appears_when_an_explicit_first_scan_is_needed(
        AnalysisStatus status, bool hasResult, bool running, bool autoScanPending, bool hasError, bool expected)
    {
        Assert.Equal(expected, StorageAnalyzerWindow.ShouldShowReadyState(status, hasResult, running, autoScanPending, hasError));
    }

    [Fact]
    public void Ready_state_uses_the_shared_empty_view_and_existing_scan_action()
    {
        var view = Window();
        XElement Named(string name) => Assert.Single(view.Descendants(), e => (string?)e.Attribute(Xaml + "Name") == name);
        var ready = Named("ReadyPanel");
        Assert.Equal("Collapsed", (string?)ready.Attribute("Visibility"));
        Assert.Equal("{StaticResource PageEmptyHost}", (string?)ready.Attribute("Style"));
        Assert.Equal(Named("OverviewPanel").Parent, ready.Parent);
        var button = Assert.Single(ready.Descendants(Wpf + "Button"));
        Assert.Equal(Named("StartScanButton"), button);
        Assert.Equal("{StaticResource PrimaryButton}", (string?)button.Attribute("Style"));
        Assert.Equal("{Binding Texts[Analysis_Start]}", (string?)button.Attribute("Content"));
        Assert.Equal((string?)Named("ScanButton").Attribute("Click"), (string?)button.Attribute("Click"));
        Assert.Contains(ready.Descendants(Wpf + "TextBlock"),
            e => (string?)e.Attribute("Text") == "{Binding Texts[Analysis_ScopeHint]}");
    }

    [Fact]
    public void Distribution_progress_is_one_way_and_indeterminate_scan_does_not_invent_a_percentage()
    {
        var bars = Window().Descendants(Wpf + "ProgressBar").ToArray();
        Assert.Equal(2, bars.Length);
        var distribution = Assert.Single(bars, b => b.Attribute("Value") is not null);
        Assert.Equal("{Binding Share, Mode=OneWay}", (string?)distribution.Attribute("Value"));
        Assert.All(bars, b => Assert.Equal("{StaticResource ThemedProgressBar}", (string?)b.Attribute("Style")));
        var scanner = Assert.Single(bars, b => (string?)b.Attribute(Xaml + "Name") == "ScanProgress");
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
        XElement Named(string name) => Assert.Single(view.Descendants(), e => (string?)e.Attribute(Xaml + "Name") == name);
        var style = Assert.Single(view.Descendants(Wpf + "Style"), e => (string?)e.Attribute(Xaml + "Key") == "AnalysisGrid");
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
    public void Choice_controls_reuse_button_chrome_and_selection_bar_has_one_summary()
    {
        var view = Window();
        XElement Named(string name) => Assert.Single(view.Descendants(), e => (string?)e.Attribute(Xaml + "Name") == name);
        var choice = Assert.Single(view.Descendants(Wpf + "Style"), e => (string?)e.Attribute(Xaml + "Key") == "AnalysisChoice");
        Assert.Equal("{StaticResource GhostButton}", (string?)choice.Attribute("BasedOn"));
        var selected = Assert.Single(view.Descendants(Wpf + "Style"), e => (string?)e.Attribute(Xaml + "Key") == "AnalysisChoiceSelected");
        Assert.Equal("{StaticResource AnalysisChoice}", (string?)selected.Attribute("BasedOn"));
        Assert.Contains(selected.Elements(Wpf + "Setter"), e =>
            (string?)e.Attribute("Property") == "Background" && (string?)e.Attribute("Value") == "{DynamicResource SelectedBrush}");
        var metric = Named("MetricButtons");
        Assert.Single(metric.Descendants(Wpf + "UniformGrid"));
        Assert.All(new[] { "OverviewTab", "MapTab", "BreakdownTab", "LargestTab", "SizeMetric", "CountMetric" }, name =>
            Assert.Equal("{StaticResource AnalysisChoice}", (string?)Named(name).Attribute("Style")));
        var footer = Named("SelectionActions");
        foreach (var name in new[] { "SelectionPrompt", "SelectionSummary", "SelectionName", "SelectionDetails", "SelectionGlyph",
                     "CopyPathButton", "AnalyzeFolderButton", "OpenButton" })
            Assert.Contains(Named(name), footer.Descendants());
        Assert.DoesNotContain(view.Descendants(), e => (string?)e.Attribute(Xaml + "Name") == "MapSelectionText");
    }

    [Fact]
    public void Folder_and_file_columns_reuse_Explorer_glyphs_and_reveal_long_paths()
    {
        var view = Window();
        Assert.Contains(view.Descendants(Wpf + "ResourceDictionary"), e =>
            (string?)e.Attribute("Source") == "../Explorer/FileGlyph.xaml");
        foreach (var (column, template, member, tooltip) in new[]
        {
            ("FolderNameColumn", "AnalysisFolderNameCell", "Name", "FullPath"),
            ("KeyColumn", "AnalysisFileKeyCell", "Key", "Key")
        })
        {
            var col = Assert.Single(view.Descendants(Wpf + "DataGridTemplateColumn"), e => (string?)e.Attribute(Xaml + "Name") == column);
            Assert.Equal(member, (string?)col.Attribute("SortMemberPath"));
            Assert.Equal("{StaticResource " + template + "}", (string?)col.Attribute("CellTemplate"));
            var cell = Assert.Single(view.Descendants(Wpf + "DataTemplate"), e => (string?)e.Attribute(Xaml + "Key") == template);
            Assert.Equal("{StaticResource FileGlyph}", (string?)Assert.Single(cell.Descendants(Wpf + "Path")).Attribute("Style"));
            var tip = Assert.Single(cell.Descendants(Wpf + "ToolTip"));
            var text = Assert.Single(tip.Descendants(Wpf + "TextBlock"));
            Assert.Equal("{Binding " + tooltip + "}", (string?)text.Attribute("Text"));
            Assert.Equal("Wrap", (string?)text.Attribute("TextWrapping"));
        }
    }

    [Fact]
    public void Table_frames_are_flush_and_only_fixed_distribution_tables_use_content_height()
    {
        var view = Window();
        XElement Named(string name) => Assert.Single(view.Descendants(), e => (string?)e.Attribute(Xaml + "Name") == name);
        var panelStyle = Assert.Single(view.Descendants(Wpf + "Style"), e => (string?)e.Attribute(Xaml + "Key") == "AnalysisTablePanel");
        Assert.Contains(panelStyle.Elements(Wpf + "Setter"), e =>
            (string?)e.Attribute("Property") == "Padding" && (string?)e.Attribute("Value") == "0");
        foreach (var name in new[] { "FolderGrid", "TypeGrid", "SizeRangeGrid", "AgeRangeGrid", "LargestGrid" })
        {
            var grid = Named(name);
            Assert.Null(grid.Attribute("Margin"));
            Assert.Equal("{StaticResource AnalysisTablePanel}", (string?)grid.Parent!.Parent!.Attribute("Style"));
        }
        Assert.Null(Named("OverviewPanel").Attribute("VerticalAlignment"));
        Assert.Equal("Top", (string?)Named("BreakdownPanel").Attribute("VerticalAlignment"));
        Assert.Equal("12", (string?)Named("MapPanel").Attribute("Padding"));
        foreach (var name in new[] { "FolderLimitPanel", "LargestCountPanel" })
        {
            Assert.Equal("Collapsed", (string?)Named(name).Attribute("Visibility"));
            Assert.Equal("{StaticResource AnalysisTableFooter}", (string?)Named(name).Attribute("Style"));
        }
    }

    [Fact]
    public void Status_strip_keeps_the_full_scan_status_and_visible_scope_summary_with_accessible_details()
    {
        var view = Window();
        XElement Named(string name) => Assert.Single(view.Descendants(), e => (string?)e.Attribute(Xaml + "Name") == name);
        var status = Named("StatusPanel");
        Assert.Equal(Wpf + "Border", status.Name);
        Assert.Equal("0,1,0,0", (string?)status.Attribute("BorderThickness"));
        Assert.Equal("32", (string?)status.Attribute("MinHeight"));
        Assert.Null(status.Attribute("Margin"));
        Assert.Contains(Named("ScanProgress"), status.Descendants());
        Assert.Equal("Wrap", (string?)Named("StatusText").Attribute("TextWrapping"));
        Assert.Equal("Polite", (string?)Named("StatusText").Attribute("AutomationProperties.LiveSetting"));
        Assert.Equal("{Binding Texts[Analysis_ScopeSummary]}", (string?)Named("ScopeSummaryText").Attribute("Text"));
        var details = Named("ScopeDetailsButton");
        Assert.Equal("ScopeDetails_Click", (string?)details.Attribute("Click"));
        Assert.Equal("{Binding Texts[Analysis_ScopeDetails]}", (string?)details.Attribute("AutomationProperties.Name"));
        Assert.Equal("{Binding Texts[FolderProperties_Hint]}", (string?)details.Attribute("AutomationProperties.HelpText"));
        Assert.Contains(status.Descendants(Wpf + "ToolTip").Descendants(Wpf + "TextBlock"), e =>
            (string?)e.Attribute("Text") == "{Binding Texts[FolderProperties_Hint]}");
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
