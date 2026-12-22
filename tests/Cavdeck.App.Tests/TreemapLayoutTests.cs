using Cavdeck.App.Features.StorageAnalysis;
using Xunit;

namespace Cavdeck.App.Tests;

public sealed class TreemapLayoutTests
{
    [Fact]
    public void Treemap_area_is_proportional_without_overlap_and_excludes_zero_values()
    {
        long[] weights = [30, 10, 0, 50, 5, 5];
        var cells = TreemapLayout.Arrange(weights, 800, 400);
        Assert.Equal(5, cells.Count);
        Assert.DoesNotContain(cells, c => c.Index == 2);
        foreach (var cell in cells)
        {
            Assert.InRange(cell.X, 0, 800);
            Assert.InRange(cell.Y, 0, 400);
            Assert.InRange(cell.X + cell.Width, 0, 800.000001);
            Assert.InRange(cell.Y + cell.Height, 0, 400.000001);
            Assert.Equal(800 * 400 * weights[cell.Index] / 100d, cell.Width * cell.Height, precision: 5);
            foreach (var other in cells.Where(c => c.Index != cell.Index))
            {
                var overlapX = Math.Min(cell.X + cell.Width, other.X + other.Width) - Math.Max(cell.X, other.X);
                var overlapY = Math.Min(cell.Y + cell.Height, other.Y + other.Height) - Math.Max(cell.Y, other.Y);
                Assert.True(overlapX <= 1e-7 || overlapY <= 1e-7);
            }
        }
        Assert.Empty(TreemapLayout.Arrange([0, 0], 800, 400));
        Assert.Empty(TreemapLayout.Arrange(weights, 0, 400));
        Assert.Equal(cells.ToArray(), TreemapLayout.Arrange(weights, 800, 400).ToArray());
    }

    [Fact]
    public void Treemap_handles_a_single_group_and_extremely_skewed_data()
    {
        Assert.Equal(new TreemapCell(0, 0, 0, 300, 200), Assert.Single(TreemapLayout.Arrange([1], 300, 200)));
        var cells = TreemapLayout.Arrange([long.MaxValue - 2, 1, 1], 300, 200);
        Assert.Equal(3, cells.Count);
        Assert.All(cells, c => Assert.True(double.IsFinite(c.Width * c.Height) && c.Width >= 0 && c.Height >= 0));
        Assert.Equal(60_000, cells.Sum(c => c.Width * c.Height), precision: 5);
    }

}
