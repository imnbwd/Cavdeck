using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Xml.Linq;
using Xunit;

namespace Cavdeck.App.Tests;

public sealed class ViewportFitDataGridTests
{
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void Opt_in_preserves_legacy_implicit_row_and_grid_styles()
    {
        var root = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "CavdeckDataGrid.xaml"));
        var implicitRow = Assert.Single(root.Descendants(Wpf + "Style"), e =>
            (string?)e.Attribute("TargetType") == "DataGridRow" && e.Attribute(Xaml + "Key") is null);
        Assert.Contains(implicitRow.Elements(Wpf + "Setter"), e =>
            (string?)e.Attribute("Property") == "BorderThickness" && (string?)e.Attribute("Value") == "3,0,0,0");
        var fitGrid = Assert.Single(root.Descendants(Wpf + "Style"), e =>
            (string?)e.Attribute(Xaml + "Key") == "ViewportFitDataGrid");
        Assert.Equal("{StaticResource {x:Type DataGrid}}", (string?)fitGrid.Attribute("BasedOn"));
        Assert.Contains(fitGrid.Elements(Wpf + "Setter"), e =>
            (string?)e.Attribute("Property") == "ScrollViewer.HorizontalScrollBarVisibility" &&
            (string?)e.Attribute("Value") == "Auto");
        var implicitGrid = Assert.Single(root.Descendants(Wpf + "Style"), e =>
            (string?)e.Attribute("TargetType") == "DataGrid" && e.Attribute(Xaml + "Key") is null);
        Assert.DoesNotContain(implicitGrid.Elements(Wpf + "Setter"), e => (string?)e.Attribute("Property") == "RowStyle");
    }

    [Theory]
    [InlineData(3, "Light", 640)]
    [InlineData(100, "Light", 640)]
    [InlineData(3, "Dark", 400)]
    [InlineData(100, "Dark", 400)]
    public void Star_columns_fit_and_genuine_overflow_can_still_scroll(int rowCount, string theme, double width)
    {
        RunSta(() =>
        {
            var host = new Grid { UseLayoutRounding = true };
            foreach (var path in new[] { $"Themes/Colors.{theme}.xaml", "Themes/Tokens.xaml", "Styles/ScrollBars.xaml", "Styles/DataGrid.xaml" })
                host.Resources.MergedDictionaries.Add(new ResourceDictionary
                    { Source = new Uri("/Cavdeck;component/" + path, UriKind.Relative) });
            var grid = new DataGrid { Style = (Style)host.Resources["ViewportFitDataGrid"],
                ItemsSource = Enumerable.Range(1, rowCount).Select(i => i.ToString()).ToArray() };
            grid.Columns.Add(new DataGridTextColumn { Header = "Name", Binding = new Binding("."),
                Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 95 });
            grid.Columns.Add(new DataGridTextColumn { Header = "Share", Binding = new Binding("."),
                Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 95 });
            var value = new DataGridTextColumn { Header = "Size", Binding = new Binding("."), Width = 100 };
            grid.Columns.Add(value);
            host.Children.Add(grid);
            var window = new Window { Width = width, Height = 280, Content = host,
                ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
            try
            {
                window.Show();
                window.UpdateLayout();
                var scroll = FindChild<ScrollViewer>(grid);
                Assert.NotNull(scroll);
                Assert.Equal(Visibility.Collapsed, scroll.ComputedHorizontalScrollBarVisibility);
                Assert.True(scroll.ScrollableWidth < 0.5, $"Unnecessary overflow: {scroll.ScrollableWidth}");
                if (rowCount == 100)
                    Assert.Equal(Visibility.Visible, scroll.ComputedVerticalScrollBarVisibility);

                // The opt-in must not hide real overflow from wide or user-resized columns.
                value.Width = 800;
                window.UpdateLayout();
                Assert.Equal(Visibility.Visible, scroll.ComputedHorizontalScrollBarVisibility);
                Assert.True(scroll.ScrollableWidth > 0);
            }
            finally { window.Close(); }
        });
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

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception e) { error = e; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "DataGrid layout test timed out");
        if (error is not null) ExceptionDispatchInfo.Capture(error).Throw();
    }
}
