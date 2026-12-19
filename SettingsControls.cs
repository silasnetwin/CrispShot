// CrispShot - fast Windows screenshot tool
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace CrispShot;

// ---------------------------------------------------------------------------

internal sealed class SettingsPalette
{
    public required Color Bg { get; init; }
    public required Color Surface { get; init; }
    public required Color InputBg { get; init; }
    public required Color Border { get; init; }
    public required Color Text { get; init; }
    public required Color Muted { get; init; }
    public required Color Accent { get; init; }
    public required Color AccentText { get; init; }
    public required Color ToggleOff { get; init; }
    public required Color Hover { get; init; }
    public required Color Divider { get; init; }

    public static SettingsPalette Dark { get; } = From(UiPalette.Dark);

    public static SettingsPalette Light { get; } = From(UiPalette.Light);

    public static SettingsPalette For(EffectiveTheme theme) => theme == EffectiveTheme.Light ? Light : Dark;

    /// <summary>
    /// Settings reuse the overlay palette so the app has one visual language
    /// instead of a separate cyan settings theme.
    /// </summary>
    private static SettingsPalette From(UiPalette p) => new()
    {
        Bg = p.WindowBg,
        Surface = p.WindowSurface,
        InputBg = p.InputBg,
        Border = p.InputBorder,
        Text = p.WindowFg,
        Muted = p.WindowMuted,
        Accent = p.AccentSolid,
        AccentText = p.AccentText,
        ToggleOff = p.ToggleOff,
        Hover = p.WindowHover,
        Divider = p.WindowDivider
    };
}

internal static class SettingsPainting
{
    public static bool IsLight(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) > 140;

    public static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t),
        (int)(a.G + (b.G - a.G) * t),
        (int)(a.B + (b.B - a.B) * t));

    public static GraphicsPath Rounded(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        int d = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
        if (d <= 0) d = 1;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal sealed class BufferedPanel : Panel
{
    public BufferedPanel() => DoubleBuffered = true;
}

internal sealed class SectionHeader : Control
{
    private SettingsPalette _palette = SettingsPalette.Dark;

    public SectionHeader(string text)
    {
        Text = text;
        Height = 22;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Font = new Font("Segoe UI Semibold", 8.25f, FontStyle.Bold, GraphicsUnit.Point);
    }

    public void ApplyPalette(SettingsPalette palette)
    {
        _palette = palette;
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        // Fully painted in OnPaint.
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? _palette.Bg);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        TextRenderer.DrawText(g, Text, Font, new Point(0, (Height - TextRenderer.MeasureText(Text, Font).Height) / 2),
            _palette.Muted, TextFormatFlags.NoPadding);
    }
}

internal sealed class RoundedField : Panel
{
    [DllImport("user32.dll")]
    private static extern bool HideCaret(IntPtr hWnd);

    public readonly TextBox Box;
    private SettingsPalette _palette = SettingsPalette.Dark;
    private bool _focused;

    /// <summary>Hides the blinking caret (e.g. for a shortcut recorder field).</summary>
    public bool SuppressCaret;

    public RoundedField(string text, bool readOnly = false)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Height = 32;
        Box = new TextBox
        {
            Text = text,
            BorderStyle = BorderStyle.None,
            ReadOnly = readOnly,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            ScrollBars = ScrollBars.None
        };
        Box.GotFocus += (_, _) => { _focused = true; HideBoxCaret(); Invalidate(); };
        Box.LostFocus += (_, _) => { _focused = false; Invalidate(); };
        Box.MouseDown += (_, _) => HideBoxCaret();
        Box.MouseUp += (_, _) => HideBoxCaret();
        Box.KeyUp += (_, _) => HideBoxCaret();
        Box.TextChanged += (_, _) => HideBoxCaret();
        Controls.Add(Box);
    }

    public void ApplyPalette(SettingsPalette palette)
    {
        _palette = palette;
        BackColor = palette.Bg;
        Box.BackColor = palette.InputBg;
        Box.ForeColor = palette.Text;
        Invalidate();
    }

    private void HideBoxCaret()
    {
        if (!SuppressCaret || !Box.IsHandleCreated) return;
        try { HideCaret(Box.Handle); } catch { }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Box != null)
            Box.SetBounds(11, Math.Max(0, (Height - Box.PreferredHeight) / 2), Math.Max(10, Width - 22), Box.PreferredHeight);
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        // Fully painted in OnPaint.
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;

        // Fill the full wrapper rect with the effective background first so rounded corners
        // never leave black artifacts (no Control.Region clipping).
        Color bgColor = Parent?.BackColor ?? _palette.Bg;
        if (bgColor.A < 255) bgColor = _palette.Bg;
        g.SmoothingMode = SmoothingMode.Default;
        using (var bg = new SolidBrush(bgColor))
            g.FillRectangle(bg, ClientRectangle);

        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = SettingsPainting.Rounded(rect, 8);
        using (var fill = new SolidBrush(_palette.InputBg))
            g.FillPath(fill, path);

        bool light = SettingsPainting.IsLight(_palette.Bg);
        var borderColor = _focused
            ? (light ? ColorTranslator.FromHtml("#007AFF") : ColorTranslator.FromHtml("#00E5FF"))
            : _palette.Border;
        using (var pen = new Pen(borderColor, _focused ? 1.5f : 1f))
            g.DrawPath(pen, path);
    }
}

internal enum ThemedButtonLook
{
    Subtle,
    Accent,
    Ghost
}

internal sealed class ThemedButton : Button
{
    private readonly ThemedButtonLook _look;
    private SettingsPalette _palette = SettingsPalette.Dark;
    private bool _hover;
    private bool _pressed;
    private bool _focused;

    public ThemedButton(string text, ThemedButtonLook look = ThemedButtonLook.Subtle)
    {
        Text = text;
        _look = look;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        FlatAppearance.MouseOverBackColor = Color.Transparent;
        FlatAppearance.MouseDownBackColor = Color.Transparent;
        FlatAppearance.CheckedBackColor = Color.Transparent;
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
    }

    protected override bool ShowFocusCues => false;
    protected override bool ShowKeyboardCues => false;

    public void ApplyPalette(SettingsPalette palette)
    {
        _palette = palette;
        BackColor = palette.Bg;
        Invalidate();
    }

    protected override void OnGotFocus(EventArgs e) { _focused = true; Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { _focused = false; Invalidate(); base.OnLostFocus(e); }
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs mevent) { _pressed = true; Invalidate(); base.OnMouseDown(mevent); }
    protected override void OnMouseUp(MouseEventArgs mevent) { _pressed = false; Invalidate(); base.OnMouseUp(mevent); }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        using var path = SettingsPainting.Rounded(new Rectangle(0, 0, Width, Height), 6);
        Region = new Region(path);
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        // Background is cleared in OnPaint to avoid corner artifacts/flicker.
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(Parent?.BackColor ?? _palette.Bg);

        bool light = SettingsPainting.IsLight(_palette.Bg);
        var accent = light ? ColorTranslator.FromHtml("#007AFF") : ColorTranslator.FromHtml("#00E5FF");
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = SettingsPainting.Rounded(rect, 6);

        Color fill;
        Color textColor;
        Color border;

        switch (_look)
        {
            case ThemedButtonLook.Accent:
                fill = _palette.Accent;
                if (_hover) fill = SettingsPainting.Mix(fill, SettingsPainting.IsLight(fill) ? Color.Black : Color.White, 0.08f);
                if (_pressed) fill = SettingsPainting.Mix(fill, Color.Black, 0.12f);
                textColor = _palette.AccentText;
                border = fill;
                break;

            case ThemedButtonLook.Ghost:
                fill = _hover ? Color.FromArgb(26, accent) : Color.Transparent;
                if (_pressed) fill = Color.FromArgb(44, accent);
                textColor = accent;
                border = Color.Transparent;
                break;

            default:
                fill = _hover ? _palette.Hover : _palette.Bg;
                if (_pressed) fill = SettingsPainting.Mix(_palette.Hover, _palette.Text, 0.06f);
                textColor = _palette.Text;
                border = _palette.Border;
                break;
        }

        if (fill.A > 0)
        {
            using var brush = new SolidBrush(fill);
            g.FillPath(brush, path);
        }

        if (border.A > 0)
        {
            using var pen = new Pen(border);
            g.DrawPath(pen, path);
        }

        TextRenderer.DrawText(g, Text, Font, rect, textColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);

        if (_focused)
        {
            var ring = new Rectangle(1, 1, Width - 3, Height - 3);
            using var ringPath = SettingsPainting.Rounded(ring, 5);
            using var ringPen = new Pen(accent, 1.5f);
            g.DrawPath(ringPen, ringPath);
        }
    }
}

internal sealed class ToggleSwitch : Control
{
    private SettingsPalette _palette = SettingsPalette.Dark;
    private bool _hover;
    private bool _isOn;
    private float _t; // 0 = off, 1 = on
    private readonly System.Windows.Forms.Timer _animTimer;

    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (_isOn == value)
            {
                _t = value ? 1f : 0f;
                return;
            }
            _isOn = value;
            if (!IsHandleCreated)
            {
                _t = value ? 1f : 0f;
                Invalidate();
                return;
            }
            _animTimer.Start();
        }
    }

    public ToggleSwitch()
    {
        Size = new Size(40, 22);
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        _animTimer = new System.Windows.Forms.Timer { Interval = 15 };
        _animTimer.Tick += (_, _) => Animate();
    }

    public void ApplyPalette(SettingsPalette palette)
    {
        _palette = palette;
        Invalidate();
    }

    private void Animate()
    {
        float target = _isOn ? 1f : 0f;
        float step = 0.18f;
        float next = _t + Math.Sign(target - _t) * step;
        if ((target - next) * Math.Sign(target - _t) <= 0f || Math.Abs(target - next) < 0.02f)
        {
            _t = target;
            _animTimer.Stop();
        }
        else
        {
            _t = next;
        }
        Invalidate();
    }

    protected override void OnClick(EventArgs e)
    {
        IsOn = !_isOn;
        base.OnClick(e);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        // Fully painted in OnPaint.
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? _palette.Bg);

        var track = new Rectangle(1, (Height - 20) / 2, 38, 20);
        using var path = SettingsPainting.Rounded(track, 10);

        // Smooth color blend based on animated position.
        var offColor = _hover ? SettingsPainting.Mix(_palette.ToggleOff, _palette.Muted, 0.3f) : _palette.ToggleOff;
        Color trackColor = SettingsPainting.Mix(offColor, _palette.Accent, Ease(_t));
        using (var brush = new SolidBrush(trackColor))
            g.FillPath(brush, path);

        int knob = 14;
        float left = track.X + 3;
        float right = track.Right - knob - 3;
        float knobX = left + (right - left) * Ease(_t);
        float knobY = track.Y + (track.Height - knob) / 2f;
        using var knobBrush = new SolidBrush(Color.White);
        g.FillEllipse(knobBrush, knobX, knobY, knob, knob);
    }

    private static float Ease(float t)
    {
        // Ease-out cubic for a smooth feel.
        t = Math.Clamp(t, 0f, 1f);
        return 1f - (float)Math.Pow(1f - t, 3);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _animTimer.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class SegmentedControl : Control
{
    private readonly string[] _items;
    private readonly Font _boldFont;
    private SettingsPalette _palette = SettingsPalette.Dark;
    private int _hoverIndex = -1;

    public int SelectedIndex;
    public event Action? SelectionChanged;

    public SegmentedControl(string[] items)
    {
        _items = items;
        Height = 30;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        _boldFont = new Font(Font, FontStyle.Bold);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _boldFont.Dispose();
        base.Dispose(disposing);
    }

    public void ApplyPalette(SettingsPalette palette)
    {
        _palette = palette;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int index = e.X * _items.Length / Math.Max(1, Width);
        index = Math.Clamp(index, 0, _items.Length - 1);
        if (index != _hoverIndex) { _hoverIndex = index; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hoverIndex = -1;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int index = Math.Clamp(e.X * _items.Length / Math.Max(1, Width), 0, _items.Length - 1);
        if (index == SelectedIndex) return;
        SelectedIndex = index;
        Invalidate();
        SelectionChanged?.Invoke();
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        // Fully painted in OnPaint.
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(Parent?.BackColor ?? _palette.Bg);

        var track = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var trackPath = SettingsPainting.Rounded(track, 8))
        {
            using (var trackBrush = new SolidBrush(_palette.InputBg))
                g.FillPath(trackBrush, trackPath);
            using var trackPen = new Pen(_palette.Border);
            g.DrawPath(trackPen, trackPath);
        }

        int segWidth = Width / _items.Length;
        for (int i = 0; i < _items.Length; i++)
        {
            var seg = new Rectangle(i * segWidth + 3, 3, segWidth - 6, Height - 7);
            bool selected = i == SelectedIndex;

            if (selected)
            {
                using var selPath = SettingsPainting.Rounded(seg, 6);
                using var selBrush = new SolidBrush(_palette.Accent);
                g.FillPath(selBrush, selPath);
            }
            else if (i == _hoverIndex)
            {
                using var hoverPath = SettingsPainting.Rounded(seg, 6);
                using var hoverBrush = new SolidBrush(Color.FromArgb(28, _palette.Text));
                g.FillPath(hoverBrush, hoverPath);
            }

            var textColor = selected ? _palette.AccentText : _palette.Muted;
            var font = selected ? _boldFont : Font;
            TextRenderer.DrawText(g, _items[i], font, seg, textColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }
}

internal static class HotkeySettingExtensions
{
    public static HotkeySetting Clone(this HotkeySetting s) => new()
    {
        Ctrl = s.Ctrl,
        Alt = s.Alt,
        Shift = s.Shift,
        Win = s.Win,
        Key = s.Key
    };
}

