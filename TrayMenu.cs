namespace CrispShot;

internal sealed class TrayMenuItem : ToolStripMenuItem
{
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? ShortcutHint { get; init; }

    public TrayMenuItem(string text, Action onClick, string? shortcutHint = null, bool bold = false)
        : base(text, null, (_, _) => onClick())
    {
        ShortcutHint = shortcutHint;
        Font = new Font("Segoe UI", 9.5f, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
        ForeColor = Color.FromArgb(0xF3, 0xF6, 0xF8);
        AutoSize = true;
    }

    public override Size GetPreferredSize(Size constrainingSize)
    {
        var baseSize = base.GetPreferredSize(constrainingSize);
        int width = baseSize.Width + 24;
        if (!string.IsNullOrWhiteSpace(ShortcutHint))
        {
            using var f = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
            var hintW = TextRenderer.MeasureText(ShortcutHint, f).Width;
            width = baseSize.Width + 40 + hintW;
        }
        return new Size(Math.Max(width, 220), Math.Max(30, baseSize.Height + 6));
    }
}

internal static class TrayMenu
{
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static ContextMenuStrip Create(params ToolStripItem[] items)
    {
        var menu = new ContextMenuStrip
        {
            Renderer = new CrispTrayMenuRenderer(),
            ShowImageMargin = false,
            ShowCheckMargin = false,
            BackColor = Color.FromArgb(0x22, 0x2B, 0x34), // SonaBar Card (dark)
            Padding = new Padding(6, 6, 6, 6),
            AutoSize = true
        };
        menu.Items.AddRange(items);
        menu.Opened += (_, _) =>
        {
            try {
                int dark = 1;
                DwmSetWindowAttribute(menu.Handle, 20, ref dark, sizeof(int));
                int round = 2;
                DwmSetWindowAttribute(menu.Handle, 33, ref round, sizeof(int));
            } catch { }
        };
        return menu;
    }

    public static ToolStripSeparator Separator() => new ToolStripSeparator();

    public static string FormatShortcut(string? shortcut)
    {
        if (string.IsNullOrWhiteSpace(shortcut)) return string.Empty;
        // Normalize to SonaBar-like spacing: "Ctrl + Shift + D"
        var parts = shortcut.Replace("+", " + ").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(" ", parts);
    }
}

internal sealed class CrispTrayMenuRenderer : ToolStripProfessionalRenderer
{
    public CrispTrayMenuRenderer() : base(new CrispTrayMenuColors()) { }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var b = new SolidBrush(Color.FromArgb(0x22, 0x2B, 0x34)); // Card
        e.Graphics.FillRectangle(b, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var pen = new Pen(Color.FromArgb(0x35, 0x41, 0x4C), 1); // Line
        // Rounded border like SonaBar (radius 10)
        var r = new Rectangle(0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
        using var path = Rounded(r, 10);
        e.Graphics.DrawPath(pen, path);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        var rect = new Rectangle(4, 2, e.Item.Width - 8, e.Item.Height - 4);
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(Color.FromArgb(0x2B, 0x35, 0x40)); // Hover
        using var path = Rounded(rect, 6);
        e.Graphics.FillPath(brush, path);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using var pen = new Pen(Color.FromArgb(0x35, 0x41, 0x4C), 1); // Line
        e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) { }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        // Label
        e.TextColor = e.Item.Enabled ? Color.FromArgb(0xF3, 0xF6, 0xF8) : Color.FromArgb(0x9A, 0xA9, 0xB5);
        e.TextRectangle = new Rectangle(14, e.TextRectangle.Top, Math.Max(0, e.Item.Width - 28), e.TextRectangle.Height);
        base.OnRenderItemText(e);

        // Right-aligned shortcut hint (SonaBar style)
        if (e.Item is TrayMenuItem tmi && !string.IsNullOrWhiteSpace(tmi.ShortcutHint))
        {
            using var f = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
            var hint = tmi.ShortcutHint!;
            var hintSize = TextRenderer.MeasureText(e.Graphics, hint, f, new Size(400, 100), TextFormatFlags.NoPadding);
            int hx = e.Item.Width - hintSize.Width - 14;
            int hy = (e.Item.Height - hintSize.Height) / 2;
            TextRenderer.DrawText(e.Graphics, hint, f, new Point(hx, hy), Color.FromArgb(0xC0, 0xCB, 0xD4), TextFormatFlags.NoPadding); // TextSecondary
        }
    }

    private static System.Drawing.Drawing2D.GraphicsPath Rounded(Rectangle rect, int radius)
    {
        var path = new System.Drawing.Drawing2D.GraphicsPath();
        int d = radius * 2;
        d = Math.Min(d, Math.Min(rect.Width, rect.Height));
        if (d <= 0) d = 1;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal sealed class CrispTrayMenuColors : ProfessionalColorTable
{
    private static readonly Color Bg = Color.FromArgb(0x22, 0x2B, 0x34);
    private static readonly Color Sel = Color.FromArgb(0x2B, 0x35, 0x40);
    private static readonly Color Border = Color.FromArgb(0x35, 0x41, 0x4C);
    public override Color MenuItemSelected => Sel;
    public override Color MenuItemSelectedGradientBegin => Sel;
    public override Color MenuItemSelectedGradientEnd => Sel;
    public override Color MenuItemBorder => Color.Transparent;
    public override Color MenuBorder => Border;
    public override Color ToolStripDropDownBackground => Bg;
    public override Color ImageMarginGradientBegin => Bg;
    public override Color ImageMarginGradientMiddle => Bg;
    public override Color ImageMarginGradientEnd => Bg;
    public override Color SeparatorDark => Border;
    public override Color SeparatorLight => Border;
}
