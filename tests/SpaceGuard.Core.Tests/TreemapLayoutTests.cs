using SpaceGuard.Core.Utilities;
using Xunit;

namespace SpaceGuard.Core.Tests;

public class TreemapLayoutTests
{
    private static readonly LayoutRect Bounds = new(0, 0, 600, 400);

    [Fact]
    public void Areas_are_proportional_and_fill_bounds()
    {
        double[] weights = { 6, 6, 4, 3, 2, 2, 1 };
        var rects = TreemapLayout.Squarify(weights, Bounds);

        var total = weights.Sum();
        for (var i = 0; i < weights.Length; i++)
            Assert.Equal(Bounds.Area * weights[i] / total, rects[i].Area, 3);
        Assert.Equal(Bounds.Area, rects.Sum(r => r.Area), 3);
    }

    [Fact]
    public void Rectangles_stay_inside_and_do_not_overlap()
    {
        var random = new Random(7);
        var weights = Enumerable.Range(0, 60).Select(_ => random.NextDouble() * 1000 + 1).ToArray();
        var rects = TreemapLayout.Squarify(weights, Bounds);

        foreach (var r in rects)
        {
            Assert.True(r.X >= -1e-6 && r.Y >= -1e-6);
            Assert.True(r.X + r.Width <= Bounds.Width + 1e-6 && r.Y + r.Height <= Bounds.Height + 1e-6);
        }

        for (var i = 0; i < rects.Length; i++)
        for (var j = i + 1; j < rects.Length; j++)
        {
            var a = rects[i];
            var b = rects[j];
            var ox = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X);
            var oy = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y);
            Assert.False(ox > 1e-6 && oy > 1e-6, $"{i} overlaps {j}");
        }
    }

    [Fact]
    public void Equal_weights_produce_near_square_cells()
    {
        var rects = TreemapLayout.Squarify(Enumerable.Repeat(1d, 16).ToArray(), new LayoutRect(0, 0, 400, 400));
        Assert.All(rects, r => Assert.InRange(Math.Max(r.Width / r.Height, r.Height / r.Width), 1, 2.01));
    }

    [Fact]
    public void Zero_weights_and_empty_bounds_are_handled()
    {
        var rects = TreemapLayout.Squarify(new[] { 5d, 0d, -1d, 5d }, Bounds);
        Assert.Equal(0, rects[1].Area);
        Assert.Equal(0, rects[2].Area);
        Assert.Equal(Bounds.Area / 2, rects[0].Area, 3);

        Assert.All(TreemapLayout.Squarify(new[] { 1d, 2d }, new LayoutRect(0, 0, 0, 100)), r => Assert.Equal(0, r.Area));
        Assert.Empty(TreemapLayout.Squarify(Array.Empty<double>(), Bounds));
    }

    [Fact]
    public void Single_item_fills_bounds()
    {
        var r = TreemapLayout.Squarify(new[] { 42d }, Bounds)[0];
        Assert.Equal(Bounds, r);
    }
}
