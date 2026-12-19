// CrispShot - fast Windows screenshot tool
namespace CrispShot;

/// <summary>
/// Pure geometry used by the selection overlay. Kept free of WinForms state so
/// the resize and handle behaviour can be unit-tested.
/// </summary>
internal static class SelectionGeometry
{
    public const int HandleSize = 8;
    public const int HandleHitInflate = 4;
    public const int MinimumSize = 10;

    public static Rectangle Normalize(Point a, Point b)
    {
        int x = Math.Min(a.X, b.X);
        int y = Math.Min(a.Y, b.Y);
        return new Rectangle(x, y, Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    }

    public static Rectangle Clamp(Rectangle rect, Size bounds)
    {
        rect.Intersect(new Rectangle(0, 0, Math.Max(0, bounds.Width), Math.Max(0, bounds.Height)));
        return rect;
    }

    /// <summary>Returns the eight resize handles in NW, N, NE, E, SE, S, SW, W order.</summary>
    public static Rectangle[] GetHandleRects(Rectangle r)
    {
        if (r.Width <= 0 || r.Height <= 0) return Array.Empty<Rectangle>();

        int half = HandleSize / 2;
        int midX = r.Left + r.Width / 2;
        int midY = r.Top + r.Height / 2;

        Point[] centers =
        [
            new Point(r.Left, r.Top),
            new Point(midX, r.Top),
            new Point(r.Right, r.Top),
            new Point(r.Right, midY),
            new Point(r.Right, r.Bottom),
            new Point(midX, r.Bottom),
            new Point(r.Left, r.Bottom),
            new Point(r.Left, midY)
        ];

        var rects = new Rectangle[centers.Length];
        for (int i = 0; i < centers.Length; i++)
            rects[i] = new Rectangle(centers[i].X - half, centers[i].Y - half, HandleSize, HandleSize);
        return rects;
    }

    /// <summary>Returns the handle index under the point, or -1.</summary>
    public static int HitTestHandle(Rectangle selection, Point point, int inflate = HandleHitInflate)
    {
        var handles = GetHandleRects(selection);
        for (int i = 0; i < handles.Length; i++)
        {
            if (Rectangle.Inflate(handles[i], inflate, inflate).Contains(point)) return i;
        }
        return -1;
    }

    /// <summary>
    /// Resizes an existing selection by dragging one handle. The result is
    /// clamped to the screen, and <c>null</c> is returned when the requested
    /// size is below the minimum (the caller keeps the last valid selection).
    /// </summary>
    public static Rectangle? TryResize(Rectangle original, int handleIndex, Point delta, Size bounds, int minimumSize = MinimumSize)
    {
        if (handleIndex is < 0 or > 7) return null;

        int left = original.Left;
        int top = original.Top;
        int right = original.Right;
        int bottom = original.Bottom;

        switch (handleIndex)
        {
            case 0: left += delta.X; top += delta.Y; break;     // NW
            case 1: top += delta.Y; break;                       // N
            case 2: top += delta.Y; right += delta.X; break;     // NE
            case 3: right += delta.X; break;                     // E
            case 4: right += delta.X; bottom += delta.Y; break;  // SE
            case 5: bottom += delta.Y; break;                    // S
            case 6: left += delta.X; bottom += delta.Y; break;   // SW
            case 7: left += delta.X; break;                      // W
        }

        var r = Normalize(new Point(left, top), new Point(right, bottom));
        r = Clamp(r, bounds);
        if (r.Width < minimumSize || r.Height < minimumSize) return null;
        return r;
    }

    /// <summary>Resize helper that keeps the original when the result is invalid.</summary>
    public static Rectangle Resize(Rectangle original, int handleIndex, Point delta, Size bounds, int minimumSize = MinimumSize) =>
        TryResize(original, handleIndex, delta, bounds, minimumSize) ?? original;
}

