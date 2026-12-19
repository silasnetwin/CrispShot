// CrispShot - fast Windows screenshot tool
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace CrispShot;

internal enum EditorTool { Pen, Arrow, Rect, Pixelate, Text }

internal sealed class EditorHitRegion
{
    public Rectangle Rect { get; }
    public Action Action { get; }
    public string? Tooltip { get; }
    public EditorHitRegion(Rectangle rect, Action action, string? tooltip = null) { Rect = rect; Action = action; Tooltip = tooltip; }
}

internal abstract class Annotation
{
    public EditorTool Tool { get; }
    public Color Color { get; }
    public float Thickness { get; }
    protected Annotation(EditorTool tool, Color color, float thickness) { Tool = tool; Color = color; Thickness = thickness; }
    public abstract bool IsValid();
    public abstract void Draw(Graphics g, Bitmap source, Point offsetForFinal, bool preview);
}

internal sealed class PenAnnotation : Annotation
{
    public List<Point> Points { get; } = new();
    public PenAnnotation(Color color, float thickness, Point start) : base(EditorTool.Pen, color, thickness)
    {
        Points.Add(start);
    }
    public override bool IsValid() => Points.Count > 1;
    public override void Draw(Graphics g, Bitmap source, Point offsetForFinal, bool preview)
    {
        if (Points.Count < 2) return;
        Point[] pts;
        if (offsetForFinal == Point.Empty)
        {
            pts = Points.ToArray();
        }
        else
        {
            pts = new Point[Points.Count];
            for (int i = 0; i < Points.Count; i++)
                pts[i] = new Point(Points[i].X - offsetForFinal.X, Points[i].Y - offsetForFinal.Y);
        }
        using var pen = new Pen(Color, Thickness) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, pts);
    }
}

internal sealed class ArrowAnnotation : Annotation
{
    public Point Start;
    public Point End;
    public ArrowAnnotation(Color color, float thickness, Point start, Point end) : base(EditorTool.Arrow, color, thickness)
    { Start = start; End = end; }
    public override bool IsValid() => Math.Abs(Start.X - End.X) + Math.Abs(Start.Y - End.Y) > 4;
    public override void Draw(Graphics g, Bitmap source, Point offsetForFinal, bool preview)
    {
        var s = new Point(Start.X - offsetForFinal.X, Start.Y - offsetForFinal.Y);
        var e = new Point(End.X - offsetForFinal.X, End.Y - offsetForFinal.Y);
        using var pen = new Pen(Color, Thickness) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        float head = Math.Max(8, Thickness * 3.5f);
        using (var cap = new AdjustableArrowCap(head * 0.55f, head))
        {
            pen.CustomEndCap = cap;
            g.DrawLine(pen, s, e);
        }
    }
}

internal sealed class RectAnnotation : Annotation
{
    public Point Start;
    public Point End;
    public RectAnnotation(Color color, float thickness, Point start, Point end) : base(EditorTool.Rect, color, thickness)
    { Start = start; End = end; }
    public override bool IsValid()
    {
        var r = Normalize(Start, End);
        return r.Width > 2 && r.Height > 2;
    }
    public override void Draw(Graphics g, Bitmap source, Point offsetForFinal, bool preview)
    {
        var r = Normalize(new Point(Start.X - offsetForFinal.X, Start.Y - offsetForFinal.Y),
                          new Point(End.X - offsetForFinal.X, End.Y - offsetForFinal.Y));
        if (r.Width <= 0 || r.Height <= 0) return;
        using var pen = new Pen(Color, Thickness) { LineJoin = LineJoin.Round };
        g.DrawRectangle(pen, r);
    }
    private static Rectangle Normalize(Point a, Point b)
        => new Rectangle(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
}

internal sealed class PixelateAnnotation : Annotation
{
    public Point Start;
    public Point End;
    public PixelateAnnotation(Point start, Point end) : base(EditorTool.Pixelate, Color.Transparent, 0)
    { Start = start; End = end; }
    public override bool IsValid()
    {
        var r = Normalize(Start, End);
        return r.Width > 3 && r.Height > 3;
    }
    public override void Draw(Graphics g, Bitmap source, Point offsetForFinal, bool preview)
    {
        // In preview mode, coordinates are in screenshot/local space and we sample from source directly.
        // In final mode, coordinates are in result-bitmap space (offset applied) and we sample from source
        // by mapping back to source coordinates.
        Rectangle rLocal = Normalize(Start, End);
        Rectangle rDraw = Normalize(new Point(Start.X - offsetForFinal.X, Start.Y - offsetForFinal.Y),
                                    new Point(End.X - offsetForFinal.X, End.Y - offsetForFinal.Y));
        if (rDraw.Width <= 0 || rDraw.Height <= 0) return;

        Rectangle sample = rLocal;
        sample.Intersect(new Rectangle(0, 0, source.Width, source.Height));
        if (sample.Width <= 0 || sample.Height <= 0) return;

        int pixelSize = Math.Max(6, Math.Min(sample.Width, sample.Height) / 12);
        pixelSize = Math.Max(6, pixelSize);
        int sw = Math.Max(1, sample.Width / pixelSize);
        int sh = Math.Max(1, sample.Height / pixelSize);

        using var tiny = new Bitmap(sw, sh);
        using (var tg = Graphics.FromImage(tiny))
        {
            tg.InterpolationMode = InterpolationMode.HighQualityBilinear;
            tg.PixelOffsetMode = PixelOffsetMode.Half;
            tg.DrawImage(source, new Rectangle(0, 0, sw, sh), sample, GraphicsUnit.Pixel);
        }

        var state = g.Save();
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.SmoothingMode = SmoothingMode.None;
        g.DrawImage(tiny, rDraw, new Rectangle(0, 0, sw, sh), GraphicsUnit.Pixel);
        g.Restore(state);
    }
    private static Rectangle Normalize(Point a, Point b)
        => new Rectangle(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
}

internal static class TextRenderUtil
{
    public static readonly string TextFontFamily = "Segoe UI";
    public static readonly string EmojiFontFamily = "Segoe UI Emoji";

    public static bool ContainsEmoji(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        var e = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext())
        {
            string el = e.GetTextElement() ?? string.Empty;
            if (IsEmojiElement(el)) return true;
        }
        return false;
    }

    private static bool IsEmojiElement(string element)
    {
        foreach (var rune in element.EnumerateRunes())
        {
            int v = rune.Value;
            if (v == 0x200D || v == 0xFE0F || v == 0x20E3) return true;
            if (v >= 0x1F1E6 && v <= 0x1F1FF) return true; // regional indicators (flags)
            if (v >= 0x1F3FB && v <= 0x1F3FF) return true; // skin tones
            if (v >= 0x2600 && v <= 0x27BF) return true;
            if (v >= 0x2300 && v <= 0x23FF) return true;
            if (v >= 0x2B00 && v <= 0x2BFF) return true;
            if (v >= 0x1F000 && v <= 0x1FAFF) return true;
            if (v >= 0x2100 && v <= 0x214F) return true;
            if (v >= 0x3200 && v <= 0x32FF) return true;
            if (v >= 0x3300 && v <= 0x33FF) return true;
        }
        if (element.Length == 1)
        {
            char c = element[0];
            if ("©®‼⁉™ℹ↔↕↖↗↘↙♠♣♥♦♨♻♾⚠⚡⚽⚾⛄⛅⛎⛔⛪⛰⛱⛲⛳⛵⛺⛽✅✊✋✨❌❎❓❔❕❗➕➖➗➰➿⭐⭕".IndexOf(c) >= 0) return true;
        }
        return false;
    }

    public static Font CreateFontForText(string? text, float fontSize, FontStyle style)
    {
        // Use Segoe UI Emoji when emoji are present so emojis render correctly (color on Win10+).
        // Segoe UI Emoji also contains Latin glyphs so mixed text still displays.
        bool hasEmoji = ContainsEmoji(text);
        string family = hasEmoji ? EmojiFontFamily : TextFontFamily;
        FontStyle useStyle = hasEmoji ? FontStyle.Regular : style;
        try { return new Font(family, fontSize, useStyle, GraphicsUnit.Point); }
        catch { return new Font(TextFontFamily, fontSize, style, GraphicsUnit.Point); }
    }

    private static FontStyle EmojiSafeStyle(FontStyle style)
    {
        // Segoe UI Emoji does not have a real bold italic style in the same way; regular renders best.
        return FontStyle.Regular;
    }

    public static void DrawTextMixed(Graphics g, string text, float fontSize, FontStyle style, Color color, PointF location)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (!ContainsEmoji(text))
        {
            using var font = new Font(TextFontFamily, fontSize, style, GraphicsUnit.Point);
            using var brush = new SolidBrush(color);
            g.DrawString(text, font, brush, location);
            return;
        }

        Point origin = Point.Round(location);
        int x = origin.X;
        int y = origin.Y;
        using var refFont = new Font(TextFontFamily, fontSize, style, GraphicsUnit.Point);
        using var emojiFont = new Font(EmojiFontFamily, fontSize, EmojiSafeStyle(style), GraphicsUnit.Point);

        var elements = new List<string>();
        var ee = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        while (ee.MoveNext()) elements.Add(ee.GetTextElement() ?? string.Empty);

        for (int i = 0; i < elements.Count; )
        {
            string el = elements[i];
            if (string.IsNullOrEmpty(el)) { i++; continue; }

            if (el == " ")
            {
                x += MeasureSpaceWidth(g, refFont);
                i++;
                continue;
            }

            bool emoji = IsEmojiElement(el);
            if (emoji)
            {
                // Group contiguous emoji-related elements (handles ZWJ sequences that were split into elements)
                string run = el;
                int j = i + 1;
                while (j < elements.Count)
                {
                    string next = elements[j];
                    if (string.IsNullOrEmpty(next)) { j++; continue; }
                    if (next == " " || !IsEmojiElement(next)) break;
                    run += next;
                    j++;
                }
                Size sz = TextRenderer.MeasureText(g, run, emojiFont, new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, run, emojiFont, new Point(x, y), color,
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping);
                int advance = Math.Max(sz.Width, 1);
                x += advance;
                i = j;
            }
            else
            {
                // Batch consecutive non-emoji elements for proper kerning
                string run = el;
                int j = i + 1;
                while (j < elements.Count)
                {
                    string next = elements[j];
                    if (string.IsNullOrEmpty(next)) { j++; continue; }
                    if (next == " " || IsEmojiElement(next)) break;
                    run += next;
                    j++;
                }
                Size sz = TextRenderer.MeasureText(g, run, refFont, new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                // Use GDI+ for normal text to preserve existing look
                using (var brush = new SolidBrush(color))
                    g.DrawString(run, refFont, brush, new PointF(x, y));
                x += sz.Width;
                i = j;
            }
        }
    }

    public static Size MeasureTextMixed(Graphics g, string text, float fontSize, FontStyle style)
    {
        if (string.IsNullOrEmpty(text)) return Size.Empty;
        if (!ContainsEmoji(text))
        {
            using var font = new Font(TextFontFamily, fontSize, style, GraphicsUnit.Point);
            return TextRenderer.MeasureText(g, text, font, new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }

        using var refFont = new Font(TextFontFamily, fontSize, style, GraphicsUnit.Point);
        using var emojiFont = new Font(EmojiFontFamily, fontSize, EmojiSafeStyle(style), GraphicsUnit.Point);

        int totalW = 0;
        int maxH = refFont.Height;
        var elements = new List<string>();
        var ee = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        while (ee.MoveNext()) elements.Add(ee.GetTextElement() ?? string.Empty);

        for (int i = 0; i < elements.Count; )
        {
            string el = elements[i];
            if (string.IsNullOrEmpty(el)) { i++; continue; }
            if (el == " ")
            {
                totalW += MeasureSpaceWidth(g, refFont);
                maxH = Math.Max(maxH, refFont.Height);
                i++;
                continue;
            }

            bool emoji = IsEmojiElement(el);
            if (emoji)
            {
                string run = el;
                int j = i + 1;
                while (j < elements.Count)
                {
                    string next = elements[j];
                    if (string.IsNullOrEmpty(next)) { j++; continue; }
                    if (next == " " || !IsEmojiElement(next)) break;
                    run += next;
                    j++;
                }
                Size sz = TextRenderer.MeasureText(g, run, emojiFont, new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                totalW += Math.Max(1, sz.Width);
                maxH = Math.Max(maxH, sz.Height);
                i = j;
            }
            else
            {
                string run = el;
                int j = i + 1;
                while (j < elements.Count)
                {
                    string next = elements[j];
                    if (string.IsNullOrEmpty(next)) { j++; continue; }
                    if (next == " " || IsEmojiElement(next)) break;
                    run += next;
                    j++;
                }
                Size sz = TextRenderer.MeasureText(g, run, refFont, new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                totalW += sz.Width;
                maxH = Math.Max(maxH, sz.Height);
                i = j;
            }
        }

        return new Size(Math.Max(1, totalW), Math.Max(1, maxH));
    }

    public static Size MeasureTextMixed(string text, float fontSize, FontStyle style)
    {
        using var bmp = new Bitmap(1, 1);
        using var g = Graphics.FromImage(bmp);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        return MeasureTextMixed(g, text, fontSize, style);
    }

    private static int MeasureSpaceWidth(Graphics g, Font font)
    {
        Size sp = TextRenderer.MeasureText(g, "M M", font, new Size(int.MaxValue, int.MaxValue),
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        Size mm = TextRenderer.MeasureText(g, "MM", font, new Size(int.MaxValue, int.MaxValue),
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        return Math.Max(1, sp.Width - mm.Width);
    }
}

internal sealed class TextAnnotation : Annotation
{
    public PointF Position;
    public string Text;
    public float FontSize;
    public RectangleF BoundsLocal;

    public TextAnnotation(Color color, float thickness, PointF position, string text) : base(EditorTool.Text, color, thickness)
    {
        Position = position;
        Text = text;
        FontSize = Math.Max(12f, 12f + thickness * 3f);
        RecomputeBounds();
    }

    public override bool IsValid() => !string.IsNullOrWhiteSpace(Text);

    public void RecomputeBounds()
    {
        string t = string.IsNullOrEmpty(Text) ? " " : Text;
        Size size = TextRenderUtil.MeasureTextMixed(t, FontSize, FontStyle.Bold);
        BoundsLocal = new RectangleF(Position.X, Position.Y, Math.Max(10, size.Width), Math.Max(10, size.Height));
    }

    public override void Draw(Graphics g, Bitmap source, Point offsetForFinal, bool preview)
    {
        if (string.IsNullOrEmpty(Text)) return;
        var p = new PointF(Position.X - offsetForFinal.X, Position.Y - offsetForFinal.Y);

        // Dark outline/shadow for readability on bright and dark backgrounds.
        Color shadow = Color.FromArgb(210, 0, 0, 0);
        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                if (dx == 0 && dy == 0) continue;
                TextRenderUtil.DrawTextMixed(g, Text, FontSize, FontStyle.Bold, shadow, new PointF(p.X + dx, p.Y + dy));
            }
        }
        TextRenderUtil.DrawTextMixed(g, Text, FontSize, FontStyle.Bold, Color, p);

        // Keep bounds in sync (local coords)
        RecomputeBounds();
    }
}

internal static class GraphicsExt
{
    public static void FillRoundedRectangleCompat(this Graphics g, Brush brush, Rectangle r, int radius)
    {
        using var path = Rounded(r, radius);
        g.FillPath(brush, path);
    }

    public static void DrawRoundedRectangleCompat(this Graphics g, Pen pen, Rectangle r, int radius)
    {
        using var path = Rounded(r, radius);
        g.DrawPath(pen, path);
    }

    private static GraphicsPath Rounded(Rectangle r, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;
        if (d <= 0)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

