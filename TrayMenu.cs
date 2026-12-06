namespace CrispShot;

internal sealed class TrayHeaderItem : ToolStripMenuItem
{
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string VersionText { get; init; } = "v1.0";

    public TrayHeaderItem(string appName, string version = "v1.0") : base(appName)
    {
        VersionText = version;
        Enabled = false;
        Font = new Font("Segoe UI Semibold", 9f, FontStyle.Regular, GraphicsUnit.Point);
        ForeColor = Color.FromArgb(0xF3, 0xF6, 0xF8);
        AutoSize = true;
    }

    public override Size GetPreferredSize(Size constrainingSize)
    {
        var baseSize = base.GetPreferredSize(constrainingSize);
        using var vf = new Font("Segoe UI", 8f, FontStyle.Regular, GraphicsUnit.Point);
        var vw = TextRenderer.MeasureText(VersionText, vf).Width;
        return new Size(Math.Max(baseSize.Width + 60 + vw, 240), Math.Max(30, baseSize.Height + 6));
    }
}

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
        int width = baseSize.Width + 28;
        if (!string.IsNullOrWhiteSpace(ShortcutHint))
        {
            using var f = new Font("Segoe UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point);
            var hintW = TextRenderer.MeasureText(ShortcutHint, f).Width;
            // main text + 36px gap + shortcut + right padding
            width = baseSize.Width + 36 + hintW + 28;
        }
        return new Size(Math.Max(width, 240), Math.Max(32, baseSize.Height + 8));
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
            BackColor = Color.FromArgb(0x22, 0x2B, 0x34),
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
        var parts = shortcut.Replace("+", " + ").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(" ", parts);
    }
}

internal sealed class CrispTrayMenuRenderer : ToolStripProfessionalRenderer
{
    public CrispTrayMenuRenderer() : base(new CrispTrayMenuColors()) { }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var b = new SolidBrush(Color.FromArgb(0x22, 0x2B, 0x34));
        e.Graphics.FillRectangle(b, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var pen = new Pen(Color.FromArgb(0x35, 0x41, 0x4C), 1);
        var r = new Rectangle(0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
        using var path = Rounded(r, 10);
        e.Graphics.DrawPath(pen, path);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (e.Item is TrayHeaderItem) return; // no hover for header
        if (!e.Item.Selected || !e.Item.Enabled) return;
        var rect = new Rectangle(4, 2, e.Item.Width - 8, e.Item.Height - 4);
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(Color.FromArgb(0x2B, 0x35, 0x40));
        using var path = Rounded(rect, 6);
        e.Graphics.FillPath(brush, path);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using var pen = new Pen(Color.FromArgb(0x35, 0x41, 0x4C), 1);
        e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) { }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        if (e.Item is TrayHeaderItem header)
        {
            // Cyan dot
            int dotSize = 6;
            int dotX = 14;
            int dotY = (e.Item.Height - dotSize) / 2;
            using (var dotBrush = new SolidBrush(Color.FromArgb(0x00, 0xE5, 0xFF)))
            {
                e.Graphics.FillEllipse(dotBrush, dotX, dotY, dotSize, dotSize);
            }

            // App name
            using (var nameFont = new Font("Segoe UI Semibold", 9f, FontStyle.Regular, GraphicsUnit.Point))
            {
                TextRenderer.DrawText(e.Graphics, header.Text, nameFont, new Point(28, (e.Item.Height - TextRenderer.MeasureText(header.Text, nameFont).Height) / 2),
                    Color.FromArgb(0xF3, 0xF6, 0xF8), TextFormatFlags.NoPadding);
            }

            // Version right-aligned
            using (var vf = new Font("Segoe UI", 8f, FontStyle.Regular, GraphicsUnit.Point))
            {
                var vSize = TextRenderer.MeasureText(e.Graphics, header.VersionText, vf, new Size(200, 50), TextFormatFlags.NoPadding);
                int vx = e.Item.Width - vSize.Width - 14;
                int vy = (e.Item.Height - vSize.Height) / 2;
                TextRenderer.DrawText(e.Graphics, header.VersionText, vf, new Point(vx, vy), Color.FromArgb(0x64, 0x74, 0x8B), TextFormatFlags.NoPadding);
            }
            return; // don't call base for header
        }

        // Normal item label
        e.TextColor = e.Item.Enabled ? Color.FromArgb(0xF3, 0xF6, 0xF8) : Color.FromArgb(0x9A, 0xA9, 0xB5);

        int rightReserved = 14;
        if (e.Item is TrayMenuItem tmi && !string.IsNullOrWhiteSpace(tmi.ShortcutHint))
        {
            using var f = new Font("Segoe UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point);
            var hint = tmi.ShortcutHint!;
            var hintSize = TextRenderer.MeasureText(e.Graphics, hint, f, new Size(400, 100), TextFormatFlags.NoPadding);
            int hx = e.Item.Width - hintSize.Width - 14;
            int hy = (e.Item.Height - hintSize.Height) / 2;
            TextRenderer.DrawText(e.Graphics, hint, f, new Point(hx, hy), Color.FromArgb(0x8B, 0x98, 0xA5), TextFormatFlags.NoPadding);
            rightReserved = hintSize.Width + 14 + 24; // 24px gap between text and shortcut
        }

        e.TextRectangle = new Rectangle(14, e.TextRectangle.Top, Math.Max(0, e.Item.Width - 14 - rightReserved), e.TextRectangle.Height);
        base.OnRenderItemText(e);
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
