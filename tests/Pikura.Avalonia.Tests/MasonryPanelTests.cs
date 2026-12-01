using Avalonia;
using Avalonia.Controls;
using Pikura.Avalonia.Views.Gallery;
using Xunit;

namespace Pikura.Avalonia.Tests;

public class MasonryPanelTests
{
    private sealed class AspectBox(double ratio) : Control
    {
        protected override Size MeasureOverride(Size available)
        {
            var w = double.IsInfinity(available.Width) ? 300 : available.Width;
            return new Size(w, w * ratio);
        }
    }

    [Theory]
    [InlineData(1290.4, 1290.0)]
    [InlineData(1286.0, 1285.7)]
    [InlineData(1100.0, 1100.0)]
    public void Stretched_Columns_Survive_Subpixel_Narrower_Arrange(double measureWidth, double arrangeWidth)
    {
        var panel = new MasonryPanel { ColumnWidth = 300, ItemSpacing = 6, StretchToFill = true };
        for (var i = 0; i < 20; i++) panel.Children.Add(new AspectBox(0.5 + i % 5 * 0.25));

        panel.Measure(new Size(measureWidth, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, arrangeWidth, panel.DesiredSize.Height));

        var bounds = panel.Children.Select(c => c.Bounds).ToList();
        var columns = bounds.Select(b => b.X).Distinct().Count();
        var expected = (int)Math.Floor((measureWidth + 6) / 306);
        if ((measureWidth - 6 * expected) / (expected + 1) >= 210) expected++;
        Assert.Equal(expected, columns);
        Assert.True(bounds.Min(b => b.X) < 1, "columns should start at the left edge");
    }

    [Theory]
    [InlineData(1365.0, 1315.0)]
    [InlineData(1365.0, 1200.0)]
    [InlineData(1200.0, 1365.0)]
    public void Stretched_Columns_Keep_Count_And_Refill_When_Arranged_At_Another_Width(double measureWidth, double arrangeWidth)
    {
        var panel = new MasonryPanel { ColumnWidth = 300, ItemSpacing = 6, StretchToFill = true };
        for (var i = 0; i < 20; i++) panel.Children.Add(new AspectBox(0.5 + i % 5 * 0.25));
        var expectedFirst = (int)Math.Floor((measureWidth + 6) / 306);
        if ((measureWidth - 6 * expectedFirst) / (expectedFirst + 1) >= 210) expectedFirst++;

        panel.Measure(new Size(measureWidth, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, arrangeWidth, panel.DesiredSize.Height));
        var first = panel.Children.Select(c => c.Bounds).ToList();
        Assert.Equal(expectedFirst, first.Select(b => b.X).Distinct().Count());
        Assert.True(Math.Abs(first.Max(b => b.Right) - arrangeWidth) < 2, "columns should fill the arranged width before the re-measure");

        // The parent keeps offering the same constraint; the follow-up measure uses the arranged width.
        panel.InvalidateMeasure();
        panel.Measure(new Size(measureWidth, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, arrangeWidth, panel.DesiredSize.Height));
        var settled = panel.Children.Select(c => c.Bounds).ToList();
        Assert.True(settled.Min(b => b.X) < 1, "columns should start at the left edge");
        Assert.True(Math.Abs(settled.Max(b => b.Right) - arrangeWidth) < 2, $"right={settled.Max(b => b.Right)} cols={settled.Select(b => b.X).Distinct().Count()} w={settled[0].Width} minX={settled.Min(b => b.X)}");
    }
}
