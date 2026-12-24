using System.Globalization;
using System.Resources;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using Cavdeck.App.Features.Explorer;
using Cavdeck.App.Localization;
using Cavdeck.Domain.Storage;
using Xunit;

namespace Cavdeck.App.Tests;

[Collection(WpfApplicationCollection.Name)]
public sealed class StorageAnalyzerVisualLayoutTests(WpfApplicationTestHost host)
{
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void Treemap_text_remains_legible_on_all_theme_fills(string theme)
    {
        var palette = XDocument.Load(Path.Combine(AppContext.BaseDirectory, $"Colors.{theme}.xaml"));
        string Color(string key) => (string)Assert.Single(palette.Descendants(Wpf + "SolidColorBrush"),
            e => (string?)e.Attribute(Xaml + "Key") == key).Attribute("Color")!;
        var foreground = Color("PrimaryTextBrush");
        foreach (var fill in new[] { "AnalysisMapBlue1Brush", "AnalysisMapBlue2Brush", "AnalysisMapBlue3Brush",
                     "SidebarBackgroundBrush", "SurfaceMutedBrush", "SelectedBrush" })
            Assert.True(Contrast(foreground, Color(fill)) >= 4.5, $"Insufficient {theme} contrast on {fill}");
        Assert.Equal(3, Enumerable.Range(1, 3).Select(i => Color($"AnalysisMapBlue{i}Brush")).Distinct().Count());
    }

    [Theory]
    [InlineData("Light", "en-US", 1100, 760)]
    [InlineData("Light", "zh-CN", 1100, 760)]
    [InlineData("Dark", "de-DE", 760, 560)]
    [InlineData("Dark", "ja-JP", 760, 560)]
    public void Analyzer_views_fit_the_real_markup_and_rasterize_at_common_scales(
        string theme, string language, double width, double height)
    {
        host.Run(theme, _ =>
        {
            // Load the real view without scan/event handlers on the shared Application STA.
            // Resolve production resources in the same scope as the desktop client.
            var source = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "CavdeckStorageAnalyzerWindow.xaml"));
            var root = source.Root!;
            root.Name = Wpf + "Window";
            root.Attribute(Xaml + "Class")!.Remove();
            root.Attribute("Style")!.Remove();
            root.SetAttributeValue(XNamespace.Xmlns + "controls", "clr-namespace:Cavdeck.App.Controls;assembly=Cavdeck");
            root.SetAttributeValue("FontFamily", "{DynamicResource FontFamilyUi}");
            root.SetAttributeValue("FontSize", "{DynamicResource FontSizeBody}");
            var resources = root.Elements().First(e => e.Name.LocalName == "AppWindow.Resources");
            resources.Name = Wpf + "Window.Resources";
            var merged = resources.Descendants(Wpf + "ResourceDictionary.MergedDictionaries").Single();
            merged.Elements().Single().SetAttributeValue("Source", Pack("Features/Explorer/FileGlyph.xaml"));
            foreach (var attr in root.DescendantsAndSelf().Attributes().Where(a =>
                         a.Name.LocalName is "Click" or "SizeChanged" or "TextChanged" or "PreviewKeyDown" or
                             "SelectionChanged" or "MouseDoubleClick").ToArray())
                attr.Remove();

            var window = (Window)XamlReader.Parse(source.ToString(SaveOptions.DisableFormatting));
            var culture = CultureInfo.GetCultureInfo(language);
            var manager = new ResourceManager("Cavdeck.App.Resources.Strings", typeof(LocalizationService).Assembly);
            var keys = root.DescendantsAndSelf().Attributes()
                .Select(a => a.Value)
                .Where(v => v.StartsWith("{Binding Texts[", StringComparison.Ordinal))
                .Select(v => v["{Binding Texts[".Length..v.IndexOf(']')]).Distinct();
            var texts = keys.ToDictionary(k => k, k => manager.GetString(k, culture)!);
            window.DataContext = new { Texts = texts, ConnectionName = "S3 test" };
            window.Language = XmlLanguage.GetLanguage(language);
            window.Width = width;
            window.Height = height;
            window.ShowInTaskbar = false;
            window.ShowActivated = false;
            window.WindowStyle = WindowStyle.None;
            T Named<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
            var footer = Named<Grid>("SelectionActions");
            var status = Named<Border>("StatusPanel");
            var statusText = Named<TextBlock>("StatusText");
            var scanDate = new DateTime(2026, 12, 24, 17, 0, 0);
            var completed = string.Format(culture, manager.GetString("Analysis_Completed", culture)!,
                "1 LIST", scanDate, "0.49 s");
            statusText.Text = completed;
            Named<FrameworkElement>("SelectionPrompt").Visibility = Visibility.Collapsed;
            Named<FrameworkElement>("SelectionSummary").Visibility = Visibility.Visible;
            Named<TextBlock>("SelectionName").Text = "very-long-folder-name/" + new string('x', 240);
            Named<TextBlock>("SelectionDetails").Text = "120 MB · 33.3%";
            Named<FrameworkElement>("SelectionGlyph").DataContext = new { FileKind = ObjectFileKind.Folder, IconKind = FileIconKind.Default };
            Named<Button>("ScanButton").Content = manager.GetString("Analysis_Rescan", culture);
            Named<TextBlock>("ScopeText").Text = "s3://test/" + new string('a', 160);
            Named<DataGrid>("FolderGrid").ItemsSource = new[]
            {
                new { Name = "video/", FullPath = "s3://test/video/", FileKind = ObjectFileKind.Folder,
                    IconKind = FileIconKind.Default, Value = "120 MB", Share = 33.3, ShareText = "33.3%" }
            };
            if (width < 820)
            {
                // Exercise the compact header arrangement from the actual SizeChanged handler.
                var scope = Named<FrameworkElement>("ScopePanel");
                var actions = Named<FrameworkElement>("HeaderActions");
                Grid.SetColumnSpan(scope, 2);
                Grid.SetRow(actions, 1);
                Grid.SetColumn(actions, 0);
                Grid.SetColumnSpan(actions, 2);
                scope.Margin = new Thickness(0, 0, 0, 6);
            }
            // The code-behind uses the same selected choice style; exercise it in the theme.
            var selected = (Style)window.FindResource("AnalysisChoiceSelected");
            Named<Button>("OverviewTab").Style = selected;
            Named<Button>("SizeMetric").Style = selected;
            try
            {
                window.Show();
                window.UpdateLayout();
                Assert.True(Named<FrameworkElement>("SelectionSummary").ActualWidth > 100);
                foreach (var button in new[] { "CopyPathButton", "AnalyzeFolderButton", "OpenButton" })
                {
                    var rect = Named<Button>(button).TransformToAncestor(footer)
                        .TransformBounds(new Rect(Named<Button>(button).RenderSize));
                    Assert.True(rect.Left >= 0 && rect.Right <= footer.ActualWidth + 1, $"{button} was clipped");
                }
                var metric = Named<Border>("MetricButtons");
                Assert.Equal(Named<Button>("SizeMetric").ActualHeight, Named<Button>("CountMetric").ActualHeight);
                Assert.True(metric.ActualWidth > 0);
                Assert.True(Named<FrameworkElement>("OverviewPanel").ActualHeight > 0);
                AssertFlushGrid(Named<DataGrid>("FolderGrid"));
                AssertFlushGrid(Named<DataGrid>("TypeGrid"));
                var visual = (FrameworkElement)window.Content;

                void AssertStatusFits()
                {
                    var region = status.TransformToAncestor(visual).TransformBounds(new Rect(status.RenderSize));
                    Assert.InRange(Math.Abs(region.Left), 0d, 1d);
                    Assert.InRange(Math.Abs(region.Right - visual.ActualWidth), 0d, 1d);
                    Assert.InRange(Math.Abs(region.Bottom - visual.ActualHeight), 0d, 1d);
                    var textRect = statusText.TransformToAncestor(status).TransformBounds(new Rect(statusText.RenderSize));
                    var scope = Named<FrameworkElement>("ScopeStatus");
                    var scopeRect = scope.TransformToAncestor(status).TransformBounds(new Rect(scope.RenderSize));
                    Assert.True(textRect.Width > 0 && textRect.Height > 0);
                    Assert.True(textRect.Right <= scopeRect.Left + 1, "Status text overlaps scope information");
                    Assert.True(scopeRect.Right <= status.ActualWidth + 1 && scopeRect.Bottom <= status.ActualHeight + 1);
                    Assert.True(Named<Button>("ScopeDetailsButton").ActualWidth > 0);
                    Assert.Equal(manager.GetString("Analysis_ScopeSummary", culture), Named<TextBlock>("ScopeSummaryText").Text);
                }
                AssertStatusFits();
                if (width >= 1100)
                    Assert.InRange(status.ActualHeight, 32d, 36d);
                // Longer partial-report messages may wrap, but must not cover the scope or disappear.
                statusText.Text = string.Format(culture, manager.GetString("Analysis_LimitedContinue", culture)!,
                    "125 LIST", scanDate, "48.3 s") + " · " + manager.GetString("Analysis_Cached", culture);
                window.UpdateLayout();
                AssertStatusFits();
                statusText.Text = completed;
                window.UpdateLayout();

                // Rasterization at typical scale factors is not a per-monitor DPI test,
                // but catches rendering failures while exercising the real resource dictionaries.
                foreach (var dpi in new[] { 96, 120, 144, 192 })
                {
                    var pixels = new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth * dpi / 96),
                        (int)Math.Ceiling(visual.ActualHeight * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
                    pixels.Render(visual);
                    var pixel = new byte[4];
                    pixels.CopyPixels(new Int32Rect(pixels.PixelWidth / 2, pixels.PixelHeight / 2, 1, 1), pixel, 4, 0);
                    Assert.True(pixel[3] > 0, "The analyzer surface was not rendered");
                }
                Named<FrameworkElement>("OverviewPanel").Visibility = Visibility.Collapsed;
                var breakdown = Named<Grid>("BreakdownPanel");
                breakdown.Visibility = Visibility.Visible;
                footer.Visibility = Visibility.Collapsed;
                Named<FrameworkElement>("FilterPanel").Visibility = Visibility.Collapsed;
                var bins = Enumerable.Range(0, 6).Select(i => new
                    { Name = $"Range {i}", Value = "120 MB", Share = 16.7, ShareText = "16.7%" }).ToArray();
                var sizeGrid = Named<DataGrid>("SizeRangeGrid");
                var ageGrid = Named<DataGrid>("AgeRangeGrid");
                sizeGrid.ItemsSource = ageGrid.ItemsSource = bins;
                window.UpdateLayout();
                AssertFlushGrid(sizeGrid);
                AssertFlushGrid(ageGrid);
                var available = ((FrameworkElement)breakdown.Parent).ActualHeight;
                Assert.True(breakdown.ActualHeight > 0 && breakdown.ActualHeight <= available + 1);
                if (width >= 1100)
                    Assert.True(breakdown.ActualHeight < available - 16, "Fixed bins should not stretch to fill the workspace");
                AssertStatusFits();

                breakdown.Visibility = Visibility.Collapsed;
                Named<FrameworkElement>("LargestPanel").Visibility = Visibility.Visible;
                footer.Visibility = Visibility.Visible;
                Named<FrameworkElement>("FilterPanel").Visibility = Visibility.Visible;
                Named<FrameworkElement>("LargestCountPanel").Visibility = Visibility.Visible;
                Named<TextBlock>("LargestCountText").Text = string.Format(culture,
                    manager.GetString("Analysis_FilterLargest", culture)!, 1, 1, 1);
                Named<FrameworkElement>("MetricButtons").Visibility = Visibility.Collapsed;
                Named<FrameworkElement>("AnalyzeFolderButton").Visibility = Visibility.Collapsed;
                Named<Button>("OverviewTab").Style = (Style)window.FindResource("AnalysisChoice");
                Named<Button>("LargestTab").Style = selected;
                var largest = Named<DataGrid>("LargestGrid");
                largest.ItemsSource = new[]
                {
                    new { Key = "reports/" + new string('a', 100) + ".pdf", FileKind = ObjectFileKind.Pdf,
                        IconKind = FileIconKind.Default, Size = "120 MB", Modified = "2026-12-22" }
                };
                window.UpdateLayout();
                AssertFlushGrid(largest);
                AssertStatusFits();
                var scroll = FindChild<ScrollViewer>(largest);
                Assert.NotNull(scroll);
                Assert.Equal(Visibility.Collapsed, scroll.ComputedHorizontalScrollBarVisibility);

                // Exercise the manual-start layout at the same window sizes and in both themes.
                foreach (var name in new[] { "TotalsPanel", "ToolbarPanel", "LargestPanel", "SelectionActions",
                             "StatusPanel", "ScanButton", "CopyButton", "ExportButton" })
                    Named<FrameworkElement>(name).Visibility = Visibility.Collapsed;
                var ready = Named<FrameworkElement>("ReadyPanel");
                ready.Visibility = Visibility.Visible;
                window.UpdateLayout();
                var start = Named<Button>("StartScanButton");
                Assert.True(start.IsVisible && start.IsEnabled);
                Assert.True(start.ActualWidth > 0 && start.ActualHeight > 0);
                Assert.Equal(manager.GetString("Analysis_Start", culture), start.Content);
                var readyRect = ready.TransformToAncestor(visual).TransformBounds(new Rect(ready.RenderSize));
                Assert.True(readyRect.Top >= 0 && readyRect.Bottom <= visual.ActualHeight + 1, "Ready panel is clipped vertically");
                Assert.True(readyRect.Left >= 0 && readyRect.Right <= visual.ActualWidth + 1, "Ready panel is clipped horizontally");
                Assert.InRange(Math.Abs(readyRect.Left + readyRect.Width / 2 - visual.ActualWidth / 2), 0d, 1d);
                Assert.False(Named<Button>("ScanButton").IsVisible);
                foreach (var dpi in new[] { 96, 120, 144, 192 })
                {
                    var pixels = new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth * dpi / 96),
                        (int)Math.Ceiling(visual.ActualHeight * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
                    pixels.Render(visual);
                }
            }
            finally { window.Close(); }
        });
    }

    private static void AssertFlushGrid(DataGrid grid)
    {
        var panel = Assert.IsType<Border>(((FrameworkElement)grid.Parent).Parent);
        Assert.Equal(new Thickness(0), panel.Padding);
        var rect = grid.TransformToAncestor(panel).TransformBounds(new Rect(grid.RenderSize));
        Assert.True(rect.Height > 0);
        Assert.InRange(Math.Abs(rect.Left - panel.BorderThickness.Left), 0d, 1d);
        Assert.InRange(Math.Abs(rect.Right - (panel.ActualWidth - panel.BorderThickness.Right)), 0d, 1d);
    }

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            if (FindChild<T>(child) is { } nested) return nested;
        }
        return null;
    }

    private static string Pack(string path) => "pack://application:,,,/Cavdeck;component/" + path;

    private static double Contrast(string a, string b)
    {
        static double Luminance(string value)
        {
            var color = (Color)ColorConverter.ConvertFromString(value);
            static double Linear(byte value)
            {
                var channel = value / 255d;
                return channel <= .04045 ? channel / 12.92 : Math.Pow((channel + .055) / 1.055, 2.4);
            }
            return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
        }
        var x = Luminance(a);
        var y = Luminance(b);
        return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
    }

}
