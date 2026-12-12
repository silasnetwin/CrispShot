using CrispShot;
using Xunit;

namespace CrispShot.Tests;

public sealed class SelectionGeometryTests
{
    [Fact]
    public void Normalize_HandlesReverseDrag()
    {
        var r = SelectionGeometry.Normalize(new Point(100, 80), new Point(20, 10));
        Assert.Equal(new Rectangle(20, 10, 80, 70), r);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(50, 0, 1)]
    [InlineData(100, 0, 2)]
    [InlineData(100, 50, 3)]
    [InlineData(100, 100, 4)]
    [InlineData(50, 100, 5)]
    [InlineData(0, 100, 6)]
    [InlineData(0, 50, 7)]
    public void HandleRects_AreCenteredOnTheSelection(int x, int y, int expectedIndex)
    {
        var selection = new Rectangle(0, 0, 100, 100);
        var handles = SelectionGeometry.GetHandleRects(selection);

        Assert.Equal(8, handles.Length);
        Assert.True(handles[expectedIndex].Contains(x, y));
        Assert.Equal(expectedIndex, SelectionGeometry.HitTestHandle(selection, new Point(x, y)));
    }

    [Fact]
    public void EmptySelection_HasNoHandles()
    {
        Assert.Empty(SelectionGeometry.GetHandleRects(Rectangle.Empty));
        Assert.Equal(-1, SelectionGeometry.HitTestHandle(Rectangle.Empty, new Point(0, 0)));
    }

    [Fact]
    public void Resize_EastHandle_GrowsWidth()
    {
        var original = new Rectangle(10, 10, 100, 80);
        var resized = SelectionGeometry.Resize(original, 3, new Point(40, 0), new Size(400, 400));
        Assert.Equal(new Rectangle(10, 10, 140, 80), resized);
    }

    [Fact]
    public void Resize_WestHandle_MovesLeftEdge()
    {
        var original = new Rectangle(100, 10, 100, 80);
        var resized = SelectionGeometry.Resize(original, 7, new Point(-25, 0), new Size(400, 400));
        Assert.Equal(new Rectangle(75, 10, 125, 80), resized);
    }

    [Fact]
    public void Resize_ClampsToScreen()
    {
        var original = new Rectangle(0, 0, 100, 100);
        var resized = SelectionGeometry.Resize(original, 0, new Point(-50, -50), new Size(100, 100));
        Assert.Equal(new Rectangle(0, 0, 100, 100), resized);
    }

    [Fact]
    public void Resize_BelowMinimum_KeepsOriginal()
    {
        var original = new Rectangle(10, 10, 100, 100);
        var resized = SelectionGeometry.Resize(original, 4, new Point(-95, -95), new Size(500, 500));
        Assert.Equal(original, resized);
        Assert.Null(SelectionGeometry.TryResize(original, 4, new Point(-95, -95), new Size(500, 500)));
    }

    [Fact]
    public void Clamp_IntersectsWithScreen()
    {
        Assert.Equal(new Rectangle(0, 0, 50, 50),
            SelectionGeometry.Clamp(new Rectangle(-20, -20, 70, 70), new Size(50, 50)));
    }
}
