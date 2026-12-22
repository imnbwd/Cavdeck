namespace Cavdeck.App.Features.StorageAnalysis;

public sealed record TreemapCell(int Index, double X, double Y, double Width, double Height);

/// <summary>Binary treemap: split the ordered weights as evenly as possible along the longer side.
/// Area is proportional to weight. Zero-valued cells have no area.</summary>
public static class TreemapLayout
{
    public static IReadOnlyList<TreemapCell> Arrange(IReadOnlyList<long> weights, double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
            return [];
        var items = weights.Select((weight, index) => (Weight: weight, Index: index))
            .Where(x => x.Weight > 0).OrderByDescending(x => x.Weight).ThenBy(x => x.Index).ToArray();
        var output = new List<TreemapCell>(items.Length);
        if (items.Length == 0) return output;
        Split(0, items.Length, 0, 0, width, height);
        return output;

        void Split(int first, int end, double x, double y, double w, double h)
        {
            if (end - first == 1)
            {
                output.Add(new(items[first].Index, x, y, w, h));
                return;
            }
            var total = items.Skip(first).Take(end - first).Sum(i => (double)i.Weight);
            var half = total / 2;
            var split = first + 1;
            double left = items[first].Weight;
            while (split < end - 1 && Math.Abs(left + items[split].Weight - half) < Math.Abs(left - half))
                left += items[split++].Weight;
            var right = items.Skip(split).Take(end - split).Sum(i => (double)i.Weight);
            var ratio = left / (left + right);
            if (w >= h)
            {
                var a = w * ratio;
                Split(first, split, x, y, a, h);
                Split(split, end, x + a, y, Math.Max(0, w - a), h);
            }
            else
            {
                var a = h * ratio;
                Split(first, split, x, y, w, a);
                Split(split, end, x, y + a, w, Math.Max(0, h - a));
            }
        }
    }
}
