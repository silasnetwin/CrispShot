namespace CrispShot;

internal enum TrayIconKind { None, Search, Refresh, Settings, Power, Camera, Folder, Dock }

internal sealed class TrayMenuItem : ToolStripMenuItem
{
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public TrayIconKind IconKind { get; init; }

    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? ShortcutHint { get; init; }

    public TrayMenuItem(string text, TrayIconKind iconKind, Action onClick, string? shortcutHint = null, bool bold = false)
        : base(text, null, (_, _) => onClick())
    {
        IconKind = iconKind;
        ShortcutHint = shortcutHint;
        Font = new Font("Segoe UI", 9.5f, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
        ForeColor = Color.FromArgb(235, 240, 245);
        Height = 32;
        AutoSize = true;
    }

    public override Size GetPreferredSize(Size constrainingSize)
    {
        var baseSize = base.GetPreferredSize(constrainingSize);
        int width = baseSize.Width + 56; // icon column + padding
        if (!string.IsNullOrWhiteSpace(ShortcutHint))
        {
            using var f = new Font("Segoe UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point);
            var hintW = TextRenderer.MeasureText(ShortcutHint, f).Width;
            width = baseSize.Width + 72 + hintW;
        }
        return new Size(Math.Max(width, 240), Math.Max(32, baseSize.Height + 10));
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
            BackColor = Color.FromArgb(22, 27, 36),
            Padding = new Padding(4, 6, 4, 6),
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
}

internal sealed class CrispTrayMenuRenderer : ToolStripProfessionalRenderer
{
    public CrispTrayMenuRenderer() : base(new CrispTrayMenuColors()) { }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var b = new SolidBrush(Color.FromArgb(22, 27, 36));
        e.Graphics.FillRectangle(b, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var pen = new Pen(Color.FromArgb(42, 52, 71), 1);
        var r = new Rectangle(0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
        e.Graphics.DrawRectangle(pen, r);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        var rect = new Rectangle(4, 2, e.Item.Width - 8, e.Item.Height - 4);
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(Color.FromArgb(35, 43, 58));
        using var path = Rounded(rect, 6);
        e.Graphics.FillPath(brush, path);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using var pen = new Pen(Color.FromArgb(42, 52, 71), 1);
        e.Graphics.DrawLine(pen, 12, y, e.Item.Width - 12, y);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) { }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        if (e.Item is TrayMenuItem tmi)
        {
            // Draw vector icon at left (always visible, independent of item.Image)
            var iconRect = new Rectangle(12, (e.Item.Height - 15) / 2, 15, 15);
            var iconColor = tmi.IconKind switch
            {
                TrayIconKind.Power => Color.FromArgb(248, 113, 113),
                TrayIconKind.Search or TrayIconKind.Camera or TrayIconKind.Dock => Color.FromArgb(0, 229, 255),
                _ => Color.FromArgb(203, 213, 225)
            };
            if (e.Item.Selected && tmi.IconKind != TrayIconKind.Power)
                iconColor = Color.FromArgb(120, 235, 255);
            DrawIcon(e.Graphics, iconRect, tmi.IconKind, iconColor);

            // Draw shortcut hint on the right of the first/main entry
            if (!string.IsNullOrWhiteSpace(tmi.ShortcutHint))
            {
                using var f = new Font("Segoe UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point);
                var hintSize = TextRenderer.MeasureText(e.Graphics, tmi.ShortcutHint, f, new Size(400, 100), TextFormatFlags.NoPadding);
                int hx = e.Item.Width - hintSize.Width - 14;
                int hy = (e.Item.Height - hintSize.Height) / 2;
                TextRenderer.DrawText(e.Graphics, tmi.ShortcutHint, f, new Point(hx, hy), Color.FromArgb(100, 116, 139), TextFormatFlags.NoPadding);
            }
        }

        // Draw label text with left offset for icon column
        e.TextColor = e.Item.Enabled ? Color.FromArgb(235, 240, 245) : Color.FromArgb(120, 130, 145);
        e.TextRectangle = new Rectangle(36, e.TextRectangle.Top, Math.Max(0, e.Item.Width - 50), e.TextRectangle.Height);
        base.OnRenderItemText(e);
    }

    public static void DrawIcon(Graphics g, Rectangle rect, TrayIconKind kind, Color color)
    {
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var pen = new Pen(color, 1.6f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
        float cx = rect.Left + rect.Width / 2f;
        float cy = rect.Top + rect.Height / 2f;

        switch (kind)
        {
            case TrayIconKind.Search:
                g.DrawEllipse(pen, rect.Left + 2, rect.Top + 2, 9, 9);
                g.DrawLine(pen, rect.Left + 9.5f, rect.Top + 9.5f, rect.Right - 2, rect.Bottom - 2);
                break;
            case TrayIconKind.Refresh:
            {
                using var arcPen = new Pen(color, 1.6f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
                g.DrawArc(arcPen, rect.Left + 2, rect.Top + 2, rect.Width - 4, rect.Height - 4, -50, 260);
                g.DrawLines(arcPen, new PointF[] { new(rect.Left + 8.5f, rect.Top + 1.5f), new(rect.Left + 12.5f, rect.Top + 3.5f), new(rect.Left + 8.5f, rect.Top + 5.5f) });
                break;
            }
            case TrayIconKind.Settings:
                g.DrawEllipse(pen, rect.Left + 4, rect.Top + 4, rect.Width - 8, rect.Height - 8);
                g.DrawEllipse(pen, rect.Left + 6.5f, rect.Top + 6.5f, rect.Width - 13, rect.Height - 13);
                for (int i = 0; i < 6; i++)
                {
                    double a = Math.PI / 3 * i;
                    float x1 = cx + (float)Math.Cos(a) * 4.2f;
                    float y1 = cy + (float)Math.Sin(a) * 4.2f;
                    float x2 = cx + (float)Math.Cos(a) * 6.8f;
                    float y2 = cy + (float)Math.Sin(a) * 6.8f;
                    g.DrawLine(pen, x1, y1, x2, y2);
                }
                break;
            case TrayIconKind.Power:
                g.DrawArc(pen, rect.Left + 2.5f, rect.Top + 3.5f, rect.Width - 5, rect.Height - 5, -60, 300);
                g.DrawLine(pen, cx, rect.Top + 1.5f, cx, rect.Top + 7.5f);
                break;
            case TrayIconKind.Camera:
                g.DrawLine(pen, rect.Left + 2, rect.Top + 5, rect.Left + 2, rect.Top + 2);
                g.DrawLine(pen, rect.Left + 2, rect.Top + 2, rect.Left + 5, rect.Top + 2);
                g.DrawLine(pen, rect.Right - 5, rect.Top + 2, rect.Right - 2, rect.Top + 2);
                g.DrawLine(pen, rect.Right - 2, rect.Top + 2, rect.Right - 2, rect.Top + 5);
                g.DrawLine(pen, rect.Left + 2, rect.Bottom - 5, rect.Left + 2, rect.Bottom - 2);
                g.DrawLine(pen, rect.Left + 2, rect.Bottom - 2, rect.Left + 5, rect.Bottom - 2);
                g.DrawLine(pen, rect.Right - 5, rect.Bottom - 2, rect.Right - 2, rect.Bottom - 2);
                g.DrawLine(pen, rect.Right - 2, rect.Bottom - 2, rect.Right - 2, rect.Bottom - 5);
                g.DrawLine(pen, rect.Left + 5, cy, rect.Right - 5, cy);
                break;
            case TrayIconKind.Folder:
                g.DrawLine(pen, rect.Left + 2, rect.Top + 5, rect.Left + 2, rect.Bottom - 2);
                g.DrawLine(pen, rect.Left + 2, rect.Bottom - 2, rect.Right - 2, rect.Bottom - 2);
                g.DrawLine(pen, rect.Right - 2, rect.Bottom - 2, rect.Right - 2, rect.Top + 5);
                g.DrawLine(pen, rect.Right - 2, rect.Top + 5, rect.Left + 7, rect.Top + 5);
                g.DrawLine(pen, rect.Left + 7, rect.Top + 5, rect.Left + 5.5f, rect.Top + 3);
                g.DrawLine(pen, rect.Left + 5.5f, rect.Top + 3, rect.Left + 2, rect.Top + 3);
                break;
            case TrayIconKind.Dock:
                g.DrawRectangle(pen, rect.Left + 2, rect.Top + 7, rect.Width - 4, rect.Height - 9);
                g.DrawLine(pen, rect.Left + 4, rect.Bottom - 4, rect.Left + 6, rect.Bottom - 4);
                g.DrawLine(pen, cx - 1, rect.Bottom - 4, cx + 1, rect.Bottom - 4);
                g.DrawLine(pen, rect.Right - 6, rect.Bottom - 4, rect.Right - 4, rect.Bottom - 4);
                break;
        }
    }

    private static System.Drawing.Drawing2D.GraphicsPath Rounded(Rectangle rect, int radius)
    {
        var path = new System.Drawing.Drawing2D.GraphicsPath();
        int d = radius * 2;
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
    private static readonly Color Bg = Color.FromArgb(22, 27, 36);
    private static readonly Color Sel = Color.FromArgb(35, 43, 58);
    private static readonly Color Border = Color.FromArgb(42, 52, 71);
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
