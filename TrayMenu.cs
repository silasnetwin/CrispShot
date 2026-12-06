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
        Padding = new Padding(28, 6, shortcutHint != null ? 110 : 18, 6);
        Height = 32;
        AutoSize = true;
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

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        // handled in OnRenderMenuItemBackground/OnRenderItemText override
        e.TextColor = e.Item.Enabled ? Color.FromArgb(235, 240, 245) : Color.FromArgb(120, 130, 145);
        // Shift text to make room for icon
        var rect = e.TextRectangle;
        rect.Offset(14, 0);
        e.TextRectangle = rect;
        base.OnRenderItemText(e);

        if (e.Item is TrayMenuItem tmi && !string.IsNullOrWhiteSpace(tmi.ShortcutHint))
        {
            using var f = new Font("Segoe UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point);
            using var b = new SolidBrush(Color.FromArgb(100, 116, 139));
            var size = e.Graphics.MeasureString(tmi.ShortcutHint, f);
            float x = e.Item.Width - size.Width - 14;
            float y = (e.Item.Height - size.Height) / 2f;
            e.Graphics.DrawString(tmi.ShortcutHint, f, b, x, y);
        }
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        // Intentionally nothing: no gray stripe
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) { }


    public static void DrawIcon(Graphics g, Rectangle rect, TrayIconKind kind, Color color)
    {
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var pen = new Pen(color, 1.6f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
        using var brush = new SolidBrush(color);
        float cx = rect.Left + rect.Width / 2f;
        float cy = rect.Top + rect.Height / 2f;

        switch (kind)
        {
            case TrayIconKind.Search:
                g.DrawEllipse(pen, rect.Left + 2, rect.Top + 2, 9, 9);
                g.DrawLine(pen, rect.Left + 9.5f, rect.Top + 9.5f, rect.Right - 2, rect.Bottom - 2);
                break;
            case TrayIconKind.Refresh:
                using (var arcPen = new Pen(color, 1.6f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
                {
                    g.DrawArc(arcPen, rect.Left + 2, rect.Top + 2, rect.Width - 4, rect.Height - 4, -50, 260);
                    // arrow head
                    var pts = new PointF[] { new(rect.Left + 8.5f, rect.Top + 1.5f), new(rect.Left + 12.5f, rect.Top + 3.5f), new(rect.Left + 8.5f, rect.Top + 5.5f) };
                    g.DrawLines(arcPen, pts);
                }
                break;
            case TrayIconKind.Settings:
                // gear simplified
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
                // crop corners / camera-ish capture icon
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

    public void RenderItemIcon(ToolStripItemRenderEventArgs e)
    {
        if (e.Item is not TrayMenuItem tmi || tmi.IconKind == TrayIconKind.None) return;
        var rect = new Rectangle(14, (e.Item.Height - 15) / 2, 15, 15);
        var color = e.Item.Selected ? Color.FromArgb(130, 220, 255) : Color.FromArgb(190, 200, 215);
        if (tmi.IconKind == TrayIconKind.Power && e.Item.Selected) color = Color.FromArgb(255, 140, 140);
        DrawIcon(e.Graphics, rect, tmi.IconKind, color);
    }

    protected override void OnRenderItemBackground(ToolStripItemRenderEventArgs e)
    {
        base.OnRenderItemBackground(e);
        RenderItemIcon(e);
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
