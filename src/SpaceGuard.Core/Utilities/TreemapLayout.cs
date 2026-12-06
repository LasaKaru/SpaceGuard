namespace SpaceGuard.Core.Utilities;

public readonly record struct LayoutRect(double X, double Y, double Width, double Height)
{
    public double Area => Width * Height;
    public bool Contains(double x, double y) => x >= X && x < X + Width && y >= Y && y < Y + Height;
}

/// <summary>
/// Squarified treemap layout (Bruls, Huizing &amp; van Wijk). Areas are proportional to the weights
/// and rectangles stay close to square, which keeps labels readable.
/// </summary>
public static class TreemapLayout
{
    /// <summary>
    /// Lays out <paramref name="weights"/> inside <paramref name="bounds"/>.
    /// Returns one rectangle per input, in input order. Zero or negative weights get an empty rectangle.
    /// </summary>
    public static LayoutRect[] Squarify(IReadOnlyList<double> weights, LayoutRect bounds)
    {
        var result = new LayoutRect[weights.Count];
        if (weights.Count == 0 || bounds.Width <= 0 || bounds.Height <= 0) return result;

        // Work on positive weights, largest first, scaled so they sum to the area.
        var order = Enumerable.Range(0, weights.Count).Where(i => weights[i] > 0).OrderByDescending(i => weights[i]).ToList();
        var total = order.Sum(i => weights[i]);
        if (total <= 0) return result;
        var scale = bounds.Area / total;
        var areas = order.Select(i => weights[i] * scale).ToList();

        var free = bounds;
        var start = 0;
        while (start < areas.Count)
        {
            var side = Math.Min(free.Width, free.Height);
            if (side <= 0) break;

            // Grow the row while the worst aspect ratio improves.
            var end = start + 1;
            var rowSum = areas[start];
            var worst = Worst(areas, start, end, rowSum, side);
            while (end < areas.Count)
            {
                var nextSum = rowSum + areas[end];
                var nextWorst = Worst(areas, start, end + 1, nextSum, side);
                if (nextWorst > worst) break;
                worst = nextWorst;
                rowSum = nextSum;
                end++;
            }

            free = PlaceRow(areas, order, start, end, rowSum, free, result);
            start = end;
        }

        return result;
    }

    private static double Worst(List<double> areas, int start, int end, double sum, double side)
    {
        double max = 0, min = double.MaxValue;
        for (var i = start; i < end; i++)
        {
            max = Math.Max(max, areas[i]);
            min = Math.Min(min, areas[i]);
        }
        var s2 = sum * sum;
        var w2 = side * side;
        return Math.Max(w2 * max / s2, s2 / (w2 * min));
    }

    private static LayoutRect PlaceRow(List<double> areas, List<int> order, int start, int end, double rowSum, LayoutRect free, LayoutRect[] result)
    {
        var last = end == areas.Count;
        if (free.Width >= free.Height)
        {
            // Column on the left side.
            var width = last ? free.Width : Math.Min(free.Width, rowSum / free.Height);
            var y = free.Y;
            for (var i = start; i < end; i++)
            {
                var h = i == end - 1 ? free.Y + free.Height - y : areas[i] / width;
                result[order[i]] = new LayoutRect(free.X, y, width, Math.Max(0, h));
                y += h;
            }
            return new LayoutRect(free.X + width, free.Y, Math.Max(0, free.Width - width), free.Height);
        }
        else
        {
            // Row along the top.
            var height = last ? free.Height : Math.Min(free.Height, rowSum / free.Width);
            var x = free.X;
            for (var i = start; i < end; i++)
            {
                var w = i == end - 1 ? free.X + free.Width - x : areas[i] / height;
                result[order[i]] = new LayoutRect(x, free.Y, Math.Max(0, w), height);
                x += w;
            }
            return new LayoutRect(free.X, free.Y + height, free.Width, Math.Max(0, free.Height - height));
        }
    }
}
