using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.IO;

namespace CrispShot;

public enum ClipMode { Rectangular, Freeform, Window, Fullscreen }

public sealed class OverlayForm : Form
{
    private Bitmap _screenshot;
    private Bitmap _darkened;
    private Point _start;
    private Point _current;
    private bool _dragging;
    private Rectangle _selection;
    private ClipMode _mode = ClipMode.Rectangular;
    private readonly List<Point> _freeformPoints = new();
    private Rectangle _hoveredWindow;
    private readonly Rectangle _virtualBounds;
    private readonly AppSettings _settings;
    private readonly Action<string>? _notify;
    private readonly bool _quickCopyMode;
    private readonly UiPalette _ui;

    // Fade/slide animation
    private System.Windows.Forms.Timer? _uiAnimTimer;
    private long _uiAnimStartTicks;
    private int _uiAnimDurationMs;
    private double _uiAnimFromOpacity;
    private double _uiAnimToOpacity;
    private float _toolbarSlideOffset;
    private float _toolbarSlideFrom;
    private float _toolbarSlideTo;
    private Action? _uiAnimOnDone;
    private bool _isClosing;

    // Mode toolbar (selection phase)
    private readonly Rectangle[] _modeButtons = new Rectangle[4];
    private readonly string[] _modeLabels = ["Rechteck", "Freihand", "Fenster", "Vollbild"];
    private readonly ClipMode[] _modeValues = [ClipMode.Rectangular, ClipMode.Freeform, ClipMode.Window, ClipMode.Fullscreen];
    private Rectangle _toolbarRect;
    private Rectangle _closeButtonRect;
    private int _hoverModeIndex = -1;
    private bool _hoverClose;

    // Editor hover/tooltip
    private EditorHitRegion? _hoverEditorHit;
    private string? _hoverTooltip;
    private Point _lastMouse;

    // Selection resize handles
    private Rectangle[] _selectionHandles = Array.Empty<Rectangle>();
    private int _activeHandleIndex = -1;
    private bool _resizingSelection;
    private Rectangle _resizeStartSelection;
    private Point _resizeStartMouse;

    // Editor phase
    private bool _editMode;
    private bool _hasSelectionFinalized;
    private EditorTool _activeTool = EditorTool.Pen;
    private Color _activeColor = Color.FromArgb(230, 60, 60); // red
    private float _activeThickness = 3f;
    private readonly List<Annotation> _annotations = new();
    private Annotation? _currentAnnotation;
    private bool _drawingAnnotation;
    private Point _annotationStart;
    private readonly List<EditorHitRegion> _editorHits = new();
    private Rectangle _editorToolbarRect;
    private TextBox? _textInput;
    private PointF _textInputLocation;
    private bool _ocrBusy;
    private bool _uploadBusy;
    private bool _pluginBusy;
    private System.Windows.Forms.Timer? _caretTimer;
    private bool _caretVisible = true;
    private TextAnnotation? _hoverAnnotation;
    private TextAnnotation? _draggingAnnotation;
    private PointF _dragAnnotationOffset;
    private bool _draggingAnnotationActive;
    private TextAnnotation? _editingAnnotationOriginal;

    private static readonly Color[] Palette = [
        Color.FromArgb(230, 60, 60),   // Red
        Color.FromArgb(245, 200, 60),  // Yellow
        Color.FromArgb(60, 200, 110),  // Green
        Color.FromArgb(70, 140, 255)   // Blue
    ];

    public OverlayForm() : this(CaptureVirtualScreen(out var bounds), bounds, new AppSettings(), null, null)
    {
    }

    internal OverlayForm(Bitmap screenshot, Rectangle virtualBounds, AppSettings settings, Action<string>? notify, Icon? appIcon)
    {
        _virtualBounds = virtualBounds;
        _screenshot = screenshot ?? throw new ArgumentNullException(nameof(screenshot));
        _darkened = CreateDarkened(_screenshot);
        _settings = settings ?? new AppSettings();
        _notify = notify;
        _quickCopyMode = _settings.QuickCopyMode;
        _ui = UiPalette.For(ThemeResolver.Resolve(_settings.ThemeMode));
        if (appIcon != null) Icon = appIcon;

        BackColor = Color.FromArgb(18, 18, 18);
        Opacity = 0;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = _virtualBounds; // initial; corrected in OnHandleCreated for DPI-aware setups
        TopMost = true;
        DoubleBuffered = true;
        Cursor = Cursors.Cross;
        KeyPreview = true;
        ShowInTaskbar = false;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.StandardDoubleClick | ControlStyles.Opaque, true);
    }

    internal static Bitmap CaptureVirtualScreen(out Rectangle bounds)
    {
        bounds = GetVirtualScreenBounds(); // physical pixels
        return CaptureScreen(bounds);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            // Keep the overlay topmost at the style level; activation is forced explicitly in ForceToForeground().
            cp.ExStyle |= WS_EX_TOPMOST;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Position with physical pixel coords to avoid DPI-scaling mismatch on multi-monitor setups.
        SetWindowPos(Handle, HWND_TOPMOST, _virtualBounds.Left, _virtualBounds.Top, _virtualBounds.Width, _virtualBounds.Height,
            SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    private static Rectangle GetVirtualScreenBounds()
    {
        int x = GetSystemMetrics(SM_XVIRTUALSCREEN);
        int y = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int w = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        int h = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        if (w <= 0 || h <= 0) return SystemInformation.VirtualScreen;
        return new Rectangle(x, y, w, h);
    }

    private static Bitmap CaptureScreen(Rectangle bounds)
    {
        var bmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        try
        {
            using var g = Graphics.FromImage(bmp);
            g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
            return bmp;
        }
        catch
        {
            bmp.Dispose();
            throw;
        }
    }

    private static Bitmap CreateDarkened(Bitmap src)
    {
        var bmp = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
        try
        {
            using var g = Graphics.FromImage(bmp);
            using var ia = new ImageAttributes();
            var cm = new ColorMatrix(new float[][]
            {
                new float[] { 0.45f, 0, 0, 0, 0 },
                new float[] { 0, 0.45f, 0, 0, 0 },
                new float[] { 0, 0, 0.45f, 0, 0 },
                new float[] { 0, 0, 0, 1f, 0 },
                new float[] { 0, 0, 0, 0, 1f }
            });
            ia.SetColorMatrix(cm);
            g.DrawImage(src, new Rectangle(0, 0, bmp.Width, bmp.Height), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
            return bmp;
        }
        catch
        {
            bmp.Dispose();
            throw;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // Render the first frame while invisible to prevent white flash.
        try { Refresh(); } catch { }
        Opacity = 0;
        _toolbarSlideOffset = -14f;
        ForceToForeground();
        StartUiAnimation(targetOpacity: 1.0, durationMs: 100, slideFrom: -14f, slideTo: 0f, onDone: null);
    }

    private void StartUiAnimation(double targetOpacity, int durationMs, float slideFrom, float slideTo, Action? onDone)
    {
        _uiAnimTimer?.Stop();
        _uiAnimTimer?.Dispose();
        _uiAnimTimer = null;

        _uiAnimFromOpacity = Opacity;
        _uiAnimToOpacity = targetOpacity;
        _uiAnimDurationMs = Math.Max(1, durationMs);
        _uiAnimStartTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        _toolbarSlideFrom = slideFrom;
        _toolbarSlideTo = slideTo;
        _toolbarSlideOffset = slideFrom;
        _uiAnimOnDone = onDone;

        _uiAnimTimer = new System.Windows.Forms.Timer { Interval = 10 };
        _uiAnimTimer.Tick += (_, _) => UiAnimationTick();
        _uiAnimTimer.Start();
    }

    private void UiAnimationTick()
    {
        double elapsedMs = (System.Diagnostics.Stopwatch.GetTimestamp() - _uiAnimStartTicks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        double t = Math.Max(0, Math.Min(1, elapsedMs / _uiAnimDurationMs));
        // Cubic ease-out
        double eased = 1 - Math.Pow(1 - t, 3);

        Opacity = _uiAnimFromOpacity + (_uiAnimToOpacity - _uiAnimFromOpacity) * eased;
        _toolbarSlideOffset = (float)(_toolbarSlideFrom + (_toolbarSlideTo - _toolbarSlideFrom) * eased);
        InvalidateToolbarArea();

        if (t >= 1)
        {
            _uiAnimTimer?.Stop();
            _uiAnimTimer?.Dispose();
            _uiAnimTimer = null;
            Opacity = _uiAnimToOpacity;
            _toolbarSlideOffset = _toolbarSlideTo;
            var done = _uiAnimOnDone;
            _uiAnimOnDone = null;
            done?.Invoke();
        }
    }

    private void InvalidateToolbarArea()
    {
        // Invalidate top strip where mode toolbar animates plus a small margin.
        var r = new Rectangle(0, 0, ClientSize.Width, Math.Max(120, _toolbarRect.Bottom + 40));
        if (r.Width > 0 && r.Height > 0) Invalidate(r);
    }

    internal void ForceToForeground()
    {
        if (IsDisposed || !IsHandleCreated) return;

        var bounds = _virtualBounds;
        ShowWindow(Handle, SW_SHOW);
        SetWindowPos(Handle, HWND_TOPMOST, bounds.Left, bounds.Top, bounds.Width, bounds.Height, SWP_SHOWWINDOW);

        IntPtr foreground = GetForegroundWindow();
        uint currentThread = GetCurrentThreadId();
        uint foregroundThread = foreground != IntPtr.Zero ? GetWindowThreadProcessId(foreground, out _) : 0;
        bool attached = false;

        try
        {
            if (foregroundThread != 0 && foregroundThread != currentThread)
            {
                attached = AttachThreadInput(currentThread, foregroundThread, true);
            }

            AllowSetForegroundWindow(ASFW_ANY);
            BringWindowToTop(Handle);
            SetForegroundWindow(Handle);
            SetActiveWindow(Handle);
            SetFocus(Handle);
            SetWindowPos(Handle, HWND_TOPMOST, bounds.Left, bounds.Top, bounds.Width, bounds.Height, SWP_SHOWWINDOW);
        }
        finally
        {
            if (attached)
            {
                AttachThreadInput(currentThread, foregroundThread, false);
            }
        }

        try { Activate(); } catch { /* best effort */ }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // Prevent default background erase to reduce flicker.
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_textInput != null)
        {
            if (keyData == Keys.Escape)
            {
                CancelTextInput();
                return true;
            }
            if (keyData == Keys.Enter)
            {
                CloseTextInput();
                return true;
            }
            // Let the TextBox handle other keys (including Ctrl+Z for text editing would be nice, but we keep simple).
            return base.ProcessCmdKey(ref msg, keyData);
        }

        if (keyData == Keys.Escape) { Cancel(); return true; }

        if (_editMode)
        {
            if (keyData == (Keys.Control | Keys.Z)) { Undo(); return true; }
            if (keyData == (Keys.Control | Keys.S)) { SaveToFile(); return true; }
            if (keyData == (Keys.Control | Keys.C)) { ConfirmSelection(); return true; }
            if (keyData == Keys.Enter) { ConfirmSelection(); return true; }
            if (keyData == Keys.P) { _activeTool = EditorTool.Pen; Invalidate(); return true; }
            if (keyData == Keys.A) { _activeTool = EditorTool.Arrow; Invalidate(); return true; }
            if (keyData == Keys.R) { _activeTool = EditorTool.Rect; Invalidate(); return true; }
            if (keyData == Keys.M) { _activeTool = EditorTool.Pixelate; Invalidate(); return true; }
            if (keyData == Keys.T) { _activeTool = EditorTool.Text; Invalidate(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        if (keyData == Keys.Enter && HasSelection()) { FinalizeSelection(); return true; }
        if (keyData == Keys.D1 || keyData == Keys.R) { SetMode(ClipMode.Rectangular); return true; }
        if (keyData == Keys.D2 || keyData == Keys.F) { SetMode(ClipMode.Freeform); return true; }
        if (keyData == Keys.D3 || keyData == Keys.W) { SetMode(ClipMode.Window); return true; }
        if (keyData == Keys.D4 || keyData == Keys.S) { SetMode(ClipMode.Fullscreen); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void SetMode(ClipMode mode)
    {
        if (_editMode) return;
        _mode = mode;
        _dragging = false;
        _selection = Rectangle.Empty;
        _freeformPoints.Clear();
        _hoveredWindow = Rectangle.Empty;
        Cursor = mode == ClipMode.Window ? Cursors.Hand : Cursors.Cross;
        if (mode == ClipMode.Fullscreen)
        {
            // Default to the monitor under the cursor; user can also click a monitor.
            _selection = GetMonitorRectLocal(PointToClient(Cursor.Position));
        }
        Invalidate();
    }

    private void Cancel()
    {
        if (_isClosing) return;
        // Do not clear the user's clipboard on cancel.
        _isClosing = true;
        StartUiAnimation(targetOpacity: 0.0, durationMs: 70, slideFrom: _toolbarSlideOffset, slideTo: _toolbarSlideOffset - 8f, onDone: () =>
        {
            if (!IsDisposed) Close();
        });
    }

    private void CloseImmediately()
    {
        if (IsDisposed) return;
        _isClosing = true;
        _uiAnimTimer?.Stop();
        _uiAnimTimer?.Dispose();
        _uiAnimTimer = null;
        Close();
    }

    private bool HasSelection()
    {
        if (_mode == ClipMode.Freeform) return _freeformPoints.Count > 2;
        return _selection.Width > 2 && _selection.Height > 2;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(_darkened, 0, 0, _darkened.Width, _darkened.Height);

        // Draw bright selection region
        if (_mode == ClipMode.Freeform && _freeformPoints.Count > 1)
        {
            using var path = new GraphicsPath();
            path.AddLines(_freeformPoints.ToArray());
            if (!_dragging && !_editMode) path.CloseFigure();
            if (_editMode) path.CloseFigure();
            var state = g.Save();
            g.SetClip(path);
            g.DrawImage(_screenshot, 0, 0, _screenshot.Width, _screenshot.Height);
            DrawAnnotations(g, preview: true);
            g.Restore(state);
            using var pen = new Pen(Color.FromArgb(255, 90, 170, 255), 2);
            g.DrawPath(pen, path);
        }
        else if (_mode == ClipMode.Window && !_dragging && !_editMode && _hoveredWindow.Width > 2)
        {
            DrawBrightRect(g, _hoveredWindow, drawAnnotations: false);
        }
        else if (_selection.Width > 0 && _selection.Height > 0)
        {
            DrawBrightRect(g, _selection, drawAnnotations: _editMode || _hasSelectionFinalized);
        }

        DrawTextHoverFrame(g);
        DrawLiveTextInput(g);

        if (_editMode)
            DrawEditorToolbar(g);
        else
            DrawToolbar(g);

        DrawHint(g);
    }

    private Rectangle GetMonitorBoundsLocalForSelection()
    {
        Rectangle sel = GetSelectionBounds();
        Point center = sel.Width > 0 && sel.Height > 0
            ? new Point(sel.Left + sel.Width / 2, sel.Top + sel.Height / 2)
            : PointToClient(Cursor.Position);
        return GetMonitorBoundsLocalForPoint(center);
    }

    private Rectangle GetMonitorBoundsLocalForPoint(Point localPoint)
    {
        try
        {
            Point screenPoint = ClientToScreenPoint(localPoint);
            var screen = Screen.FromPoint(screenPoint);
            Rectangle local = VirtualToLocal(screen.Bounds);
            local.Intersect(new Rectangle(0, 0, _screenshot.Width, _screenshot.Height));
            if (local.Width > 0 && local.Height > 0) return local;
        }
        catch { }
        return new Rectangle(0, 0, _screenshot.Width, _screenshot.Height);
    }

    private void DrawBrightRect(Graphics g, Rectangle r, bool drawAnnotations)
    {
        r = Rectangle.Intersect(r, new Rectangle(0, 0, _screenshot.Width, _screenshot.Height));
        if (r.Width <= 0 || r.Height <= 0) return;
        g.DrawImage(_screenshot, r, r, GraphicsUnit.Pixel);
        if (drawAnnotations)
        {
            var state = g.Save();
            g.SetClip(r);
            DrawAnnotations(g, preview: true);
            g.Restore(state);
        }

        // Selection border: fine white/blue line
        using (var pen = new Pen(Color.FromArgb(235, 120, 185, 255), 1.5f))
            g.DrawRectangle(pen, r);

        DrawSelectionHandles(g, r);
        DrawSelectionBadge(g, r);
    }

    private void DrawSelectionBadge(Graphics g, Rectangle r)
    {
        string label = $"{r.Width} x {r.Height}";
        using var font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        var size = g.MeasureString(label, font);
        int padX = 8;
        int padY = 4;
        int bw = (int)Math.Ceiling(size.Width) + padX * 2;
        int bh = (int)Math.Ceiling(size.Height) + padY * 2;

        var monitor = GetMonitorBoundsLocalForSelection();
        int x = r.Left;
        int y = r.Top - bh - 6;
        if (y < monitor.Top + 4) y = r.Top + 8; // inside top-left if no space above
        if (x + bw > monitor.Right - 4) x = monitor.Right - bw - 4;
        if (x < monitor.Left + 4) x = monitor.Left + 4;
        if (y + bh > monitor.Bottom - 4) y = monitor.Bottom - bh - 4;

        var badge = new Rectangle(x, y, bw, bh);
        using (var bgBrush = new SolidBrush(_ui.BadgeBg))
            g.FillRoundedRectangleCompat(bgBrush, badge, 6);
        using (var border = new Pen(_ui.BadgeBorder))
            g.DrawRoundedRectangleCompat(border, badge, 6);
        using (var fg = new SolidBrush(_ui.BadgeText))
            g.DrawString(label, font, fg, x + padX, y + padY - 1);
    }

    private void DrawSelectionHandles(Graphics g, Rectangle r)
    {
        _selectionHandles = GetHandleRects(r);
        if (_selectionHandles.Length == 0) return;
        // Only show handles in edit mode (selection finalized, user can adjust before copy)
        if (!_editMode) return;
        if (_mode == ClipMode.Freeform) return;

        for (int i = 0; i < _selectionHandles.Length; i++)
        {
            var hr = _selectionHandles[i];
            using (var fill = new SolidBrush(Color.FromArgb(245, 245, 245)))
                g.FillEllipse(fill, hr);
            using (var stroke = new Pen(Color.FromArgb(70, 130, 220), 1.5f))
                g.DrawEllipse(stroke, hr);
        }
    }

    private static Rectangle[] GetHandleRects(Rectangle r)
    {
        if (r.Width <= 0 || r.Height <= 0) return Array.Empty<Rectangle>();
        int s = 8;
        int hs = s / 2;
        int mx = r.Left + r.Width / 2;
        int my = r.Top + r.Height / 2;
        Point[] centers =
        [
            new Point(r.Left, r.Top),      // 0 NW
            new Point(mx, r.Top),           // 1 N
            new Point(r.Right, r.Top),      // 2 NE
            new Point(r.Right, my),         // 3 E
            new Point(r.Right, r.Bottom),   // 4 SE
            new Point(mx, r.Bottom),        // 5 S
            new Point(r.Left, r.Bottom),    // 6 SW
            new Point(r.Left, my)           // 7 W
        ];
        var rects = new Rectangle[centers.Length];
        for (int i = 0; i < centers.Length; i++)
            rects[i] = new Rectangle(centers[i].X - hs, centers[i].Y - hs, s, s);
        return rects;
    }

    private static Cursor CursorForHandle(int index) => index switch
    {
        0 or 4 => Cursors.SizeNWSE,
        1 or 5 => Cursors.SizeNS,
        2 or 6 => Cursors.SizeNESW,
        3 or 7 => Cursors.SizeWE,
        _ => Cursors.Cross
    };

    private void DrawToolbar(Graphics g)
    {
        int iconSize = 16;
        int btnH = 36;
        int padX = 12;
        int gap = 4;
        int sepGap = 8;
        int closeW = 36;

        // Measure widths
        int[] btnW = new int[_modeButtons.Length];
        using (var font = new Font("Segoe UI", 9f))
        {
            for (int i = 0; i < _modeButtons.Length; i++)
            {
                var sz = TextRenderer.MeasureText(g, _modeLabels[i], font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
                btnW[i] = padX + iconSize + 8 + sz.Width + padX + 10;
            }
        }

        int sumW = 0; for (int i = 0; i < btnW.Length; i++) sumW += btnW[i];
        int totalW = sumW + gap * (_modeButtons.Length - 1) + sepGap + 1 + sepGap + closeW;
        Rectangle monitor = GetMonitorBoundsLocalForPoint(_lastMouse != Point.Empty ? _lastMouse : PointToClient(Cursor.Position));
        int x = monitor.Left + (monitor.Width - totalW) / 2;
        int y = monitor.Top + 14 + (int)Math.Round(_toolbarSlideOffset);
        _toolbarRect = new Rectangle(x - 14, y - 8, totalW + 28, btnH + 16);

        // Soft shadow
        var shadowRect = _toolbarRect; shadowRect.Offset(0, 2);
        using (var shadow = new SolidBrush(_ui.PanelShadow))
            g.FillRoundedRectangleCompat(shadow, shadowRect, 14);

        // Pill background
        using (var bg = new SolidBrush(_ui.PanelBg))
            g.FillRoundedRectangleCompat(bg, _toolbarRect, 14);
        using (var border = new Pen(_ui.PanelBorder, 1f))
            g.DrawRoundedRectangleCompat(border, _toolbarRect, 14);

        int cx = x;
        for (int i = 0; i < _modeButtons.Length; i++)
        {
            var r = new Rectangle(cx, y, btnW[i], btnH);
            _modeButtons[i] = r;
            bool active = _mode == _modeValues[i];
            bool hover = _hoverModeIndex == i;

            if (active)
            {
                using var activeBg = new SolidBrush(_ui.ButtonActiveBg);
                g.FillRoundedRectangleCompat(activeBg, r, 8);
                // subtle accent underline
                using var accent = new SolidBrush(_ui.Accent);
                g.FillRoundedRectangleCompat(accent, new Rectangle(r.Left + 14, r.Bottom - 3, r.Width - 28, 3), 1);
            }
            else if (hover)
            {
                using var hoverBg = new SolidBrush(_ui.ButtonHover);
                g.FillRoundedRectangleCompat(hoverBg, r, 8);
            }

            // Icon
            int ix = r.Left + padX;
            int iy = r.Top + (r.Height - iconSize) / 2;
            Color iconColor = active ? (_ui.Kind == EffectiveTheme.Light ? _ui.Accent : _ui.Icon) : (hover ? _ui.Icon : _ui.IconMuted);
            DrawModeIcon(g, new Rectangle(ix, iy, iconSize, iconSize), _modeValues[i], iconColor);

            // Label
            using var font = new Font("Segoe UI", 9f, active ? FontStyle.Bold : FontStyle.Regular);
            Color labelColor = active ? (_ui.Kind == EffectiveTheme.Light ? _ui.Accent : _ui.Text) : _ui.TextMuted;
            using var fg = new SolidBrush(labelColor);
            var textRect = new Rectangle(ix + iconSize + 8, r.Top, r.Width - (iconSize + 8 + padX), r.Height);
            using var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.None };
            g.DrawString(_modeLabels[i], font, fg, textRect, sf);

            cx += btnW[i] + gap;
        }

        // Separator
        int sepX = cx - gap + sepGap;
        using (var sepPen = new Pen(_ui.Separator, 1f))
            g.DrawLine(sepPen, sepX, y + 7, sepX, y + btnH - 7);

        // Close button
        _closeButtonRect = new Rectangle(sepX + sepGap, y, closeW, btnH);
        if (_hoverClose)
        {
            using var hoverBg = new SolidBrush(_ui.CloseHoverBg);
            g.FillRoundedRectangleCompat(hoverBg, _closeButtonRect, 8);
        }
        using (var xpen = new Pen(_hoverClose ? _ui.CloseHoverFg : _ui.IconMuted, 1.6f))
        {
            int mx = _closeButtonRect.Left + _closeButtonRect.Width / 2;
            int my = _closeButtonRect.Top + _closeButtonRect.Height / 2;
            g.DrawLine(xpen, mx - 5, my - 5, mx + 5, my + 5);
            g.DrawLine(xpen, mx + 5, my - 5, mx - 5, my + 5);
        }

        // Tooltip for mode hover
        if (_hoverModeIndex >= 0 && _hoverModeIndex < _modeLabels.Length)
        {
            string tip = _modeLabels[_hoverModeIndex] switch
            {
                "Rechteck" => "Rechteck-Auswahl",
                "Freihand" => "Freihand-Auswahl",
                "Fenster" => "Fenster-Auswahl",
                "Vollbild" => "Monitor/Vollbild aufnehmen",
                _ => _modeLabels[_hoverModeIndex]
            };
            DrawTopTooltip(g, _modeButtons[_hoverModeIndex], tip);
        }
        else if (_hoverClose)
        {
            DrawTopTooltip(g, _closeButtonRect, "Schließen (Esc)");
        }
    }

    private void DrawTopTooltip(Graphics g, Rectangle anchor, string text)
    {
        using var font = new Font("Segoe UI", 9f);
        var size = g.MeasureString(text, font);
        int padX = 8, padY = 4;
        int w = (int)size.Width + padX * 2;
        int h = (int)size.Height + padY * 2;
        int x = anchor.Left + (anchor.Width - w) / 2;
        int y = _toolbarRect.Bottom + 8;
        if (x < 8) x = 8;
        if (x + w > ClientSize.Width - 8) x = ClientSize.Width - w - 8;
        var r = new Rectangle(x, y, w, h);
        using (var bg = new SolidBrush(_ui.TooltipBg))
            g.FillRoundedRectangleCompat(bg, r, 6);
        using (var border = new Pen(_ui.TooltipBorder))
            g.DrawRoundedRectangleCompat(border, r, 6);
        using (var fg = new SolidBrush(_ui.TooltipText))
            g.DrawString(text, font, fg, x + padX, y + padY - 1);
    }

    private static void DrawModeIcon(Graphics g, Rectangle r, ClipMode mode, Color color)
    {
        using var pen = new Pen(color, 1.6f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var brush = new SolidBrush(color);
        switch (mode)
        {
            case ClipMode.Rectangular:
                g.DrawRectangle(pen, r.Left + 1, r.Top + 2, r.Width - 3, r.Height - 5);
                break;
            case ClipMode.Freeform:
                using (var path = new GraphicsPath())
                {
                    path.AddBezier(r.Left + 1, r.Bottom - 4, r.Left + 2, r.Top + 1, r.Right - 4, r.Top + 3, r.Right - 2, r.Bottom - 3);
                    path.AddBezier(r.Right - 2, r.Bottom - 3, r.Right - 6, r.Bottom - 7, r.Left + 5, r.Bottom - 1, r.Left + 1, r.Bottom - 4);
                    g.DrawPath(pen, path);
                }
                break;
            case ClipMode.Window:
                g.DrawRectangle(pen, r.Left + 1, r.Top + 3, r.Width - 3, r.Height - 5);
                g.DrawLine(pen, r.Left + 1, r.Top + 6, r.Right - 2, r.Top + 6);
                g.FillRectangle(brush, r.Left + 3, r.Top + 4, 2, 1);
                break;
            case ClipMode.Fullscreen:
                g.DrawRectangle(pen, r.Left + 2, r.Top + 3, r.Width - 5, r.Height - 6);
                // corner marks
                g.DrawLine(pen, r.Left, r.Top + 2, r.Left, r.Top); g.DrawLine(pen, r.Left, r.Top, r.Left + 2, r.Top);
                g.DrawLine(pen, r.Right - 1, r.Top, r.Right - 3, r.Top); g.DrawLine(pen, r.Right - 1, r.Top, r.Right - 1, r.Top + 2);
                g.DrawLine(pen, r.Left, r.Bottom - 3, r.Left, r.Bottom - 1); g.DrawLine(pen, r.Left, r.Bottom - 1, r.Left + 2, r.Bottom - 1);
                g.DrawLine(pen, r.Right - 1, r.Bottom - 3, r.Right - 1, r.Bottom - 1); g.DrawLine(pen, r.Right - 3, r.Bottom - 1, r.Right - 1, r.Bottom - 1);
                break;
        }
    }
    private void DrawHint(Graphics g)
    {
        if (_editMode) return;
        string hint = "Ziehen zum Auswählen  |  Enter Kopieren  |  Esc Abbrechen  |  R/F/W/S Modus  |  Full: Monitor klicken";
        using var font = new Font("Segoe UI", 9f);
        var size = g.MeasureString(hint, font);
        int padX = 14;
        int padY = 7;
        int w = (int)size.Width + padX * 2;
        int h = (int)size.Height + padY * 2;

        Rectangle monitor = _editMode
            ? GetMonitorBoundsLocalForSelection()
            : GetMonitorBoundsLocalForPoint(_lastMouse != Point.Empty ? _lastMouse : PointToClient(Cursor.Position));
        int x = monitor.Left + (monitor.Width - w) / 2;
        int y = monitor.Bottom - h - 18;
        if (x < monitor.Left + 8) x = monitor.Left + 8;
        if (y < monitor.Top + 8) y = monitor.Top + 8;

        var r = new Rectangle(x, y, w, h);
        using (var bg = new SolidBrush(_ui.HintBg))
            g.FillRoundedRectangleCompat(bg, r, 10);
        using (var border = new Pen(_ui.HintBorder, 1f))
            g.DrawRoundedRectangleCompat(border, r, 10);
        using (var fg = new SolidBrush(_ui.HintText))
            g.DrawString(hint, font, fg, x + padX, y + padY - 1);
    }
    private void DrawEditorToolbar(Graphics g)
    {
        _editorHits.Clear();
        if (_selection.Width <= 0 || _selection.Height <= 0) return;

        int btn = 34;
        int pad = 5;
        int sep = 10;
        int swatch = 22;
        var dynamicPlugins = DeduplicatePlugins(CrispShotPluginRuntime.DynamicPluginsSnapshot());
        // Menu-only plugins (frames, markdown, quick upload, OCR) do not get their own
        // toolbar buttons; they are collapsed into the single "Plugins" menu button.
        var pluginEntries = BuildPluginMenuEntries(dynamicPlugins);
        string pluginLabel = pluginEntries.Count <= 1 ? "Plugins" : $"Plugins ({pluginEntries.Count})";
        int pluginBtnW = pluginEntries.Count > 0 ? MeasurePluginButtonWidth(pluginLabel) : 0;

        // Width of everything that is actually painted, in draw order.
        int toolButtons = 4 + (CrispShotPluginRuntime.PrivacyBlurEnabled ? 1 : 0);
        int totalW = toolButtons * btn + (toolButtons - 1) * pad + sep;
        totalW += swatch * 4 + pad * 3 + sep;
        totalW += 26 * 3 + pad * 2 + sep;
        totalW += btn * 4 + pad * 4;
        if (pluginEntries.Count > 0)
            totalW += 4 + 1 + 8 + pluginBtnW + pad;
        int th = 46;
        var monitor = GetMonitorBoundsLocalForSelection();
        int margin = 10;
        int dockMargin = 16;

        bool fillsMonitorVertically = _selection.Top <= monitor.Top + 2 && _selection.Bottom >= monitor.Bottom - 2;

        int x = _selection.Left + (_selection.Width - totalW) / 2;
        int y;

        if (fillsMonitorVertically)
        {
            // Fullscreen selection: floating dock inside bottom.
            y = monitor.Bottom - th - dockMargin;
        }
        else
        {
            // Prefer below selection.
            y = _selection.Bottom + margin;
            if (y + th > monitor.Bottom - margin)
            {
                // Try above selection.
                int yAbove = _selection.Top - th - margin;
                if (yAbove >= monitor.Top + margin)
                    y = yAbove;
                else
                {
                    // Clamp inside monitor (prefer keeping visible).
                    y = Math.Max(monitor.Top + margin, monitor.Bottom - th - margin);
                }
            }
        }

        // Clamp horizontally/vertically to monitor.
        if (x < monitor.Left + margin) x = monitor.Left + margin;
        if (x + totalW > monitor.Right - margin) x = monitor.Right - totalW - margin;
        if (y < monitor.Top + margin) y = monitor.Top + margin;
        if (y + th > monitor.Bottom - margin) y = monitor.Bottom - th - margin;

        _editorToolbarRect = new Rectangle(x - 10, y - 6, totalW + 20, th);
        using (var bg = new SolidBrush(_ui.EditorBg))
            g.FillRoundedRectangleCompat(bg, _editorToolbarRect, 12);
        using (var border = new Pen(_ui.EditorBorder))
            g.DrawRoundedRectangleCompat(border, _editorToolbarRect, 12);

        int cx = x;

        // Tool buttons
        cx = DrawToolButton(g, cx, y, btn, "✎", "Stift", EditorTool.Pen, _activeTool == EditorTool.Pen);
        cx += pad;
        cx = DrawToolButton(g, cx, y, btn, "→", "Pfeil", EditorTool.Arrow, _activeTool == EditorTool.Arrow);
        cx += pad;
        cx = DrawToolButton(g, cx, y, btn, "▢", "Rechteck", EditorTool.Rect, _activeTool == EditorTool.Rect);
        cx += pad;
        if (CrispShotPluginRuntime.PrivacyBlurEnabled)
        {
            cx = DrawToolButton(g, cx, y, btn, "B", "Blur / Schwärzen (Plugin)", EditorTool.Pixelate, _activeTool == EditorTool.Pixelate);
            cx += pad;
        }
        cx = DrawToolButton(g, cx, y, btn, "T", "Text", EditorTool.Text, _activeTool == EditorTool.Text);
        cx += sep;

        // Color swatches
        for (int i = 0; i < Palette.Length; i++)
        {
            int colorIndex = i;
            var r = new Rectangle(cx, y + (btn - swatch) / 2, swatch, swatch);
            bool active = _activeColor.ToArgb() == Palette[colorIndex].ToArgb() && _activeTool != EditorTool.Pixelate;
            bool hover = _hoverEditorHit != null && _hoverEditorHit.Rect == r;
            using (var b = new SolidBrush(Palette[colorIndex]))
                g.FillEllipse(b, r);
            using (var p = new Pen(active ? (_ui.Kind == EffectiveTheme.Light ? Color.FromArgb(40, 40, 40) : Color.White) : _ui.SwatchBorder, active ? 2.5f : 1f))
                g.DrawEllipse(p, r);
            if (hover) { using var hoverPen = new Pen(_ui.SwatchHoverBorder, 1.5f); g.DrawEllipse(hoverPen, Rectangle.Inflate(r, 2, 2)); }
            string[] colorNames = ["Rot", "Gelb", "Grün", "Blau"];
            string tip = colorIndex >= 0 && colorIndex < colorNames.Length ? colorNames[colorIndex] : "Farbe";
            _editorHits.Add(new EditorHitRegion(r, () =>
            {
                if (colorIndex < 0 || colorIndex >= Palette.Length) return;
                _activeColor = Palette[colorIndex];
                if (_activeTool == EditorTool.Pixelate) _activeTool = EditorTool.Rect;
                Invalidate();
            }, tip));
            cx += swatch + pad;
        }
        cx += sep - pad;

        // Thickness
        int[] sizes = [2, 4, 7];
        for (int i = 0; i < sizes.Length; i++)
        {
            var r = new Rectangle(cx, y + 4, 26, btn - 8);
            bool active = Math.Abs(_activeThickness - sizes[i]) < 0.5f;
            bool hover = _hoverEditorHit != null && _hoverEditorHit.Rect == r;
            Color tbg = active ? _ui.ButtonActiveBg : (hover ? _ui.ToolHover : _ui.ToolBg);
            // In light mode, active thickness button should read as selected (blue tint) but keep dot visible.
            if (active && _ui.Kind == EffectiveTheme.Light) tbg = Color.FromArgb(230, 232, 242, 255);
            using (var b = new SolidBrush(tbg))
                g.FillRoundedRectangleCompat(b, r, 5);
            using (var border = new Pen(active ? _ui.Accent : _ui.PanelBorder, 1f))
                g.DrawRoundedRectangleCompat(border, r, 5);
            int dot = Math.Max(3, sizes[i]);
            Color dotColor = ColorLuma(tbg) > 150 ? Color.FromArgb(30, 30, 30) : Color.FromArgb(245, 245, 245);
            using (var dotB = new SolidBrush(dotColor))
                g.FillEllipse(dotB, r.Left + (r.Width - dot) / 2, r.Top + (r.Height - dot) / 2, dot, dot);
            float t = sizes[i];
            _editorHits.Add(new EditorHitRegion(r, () => { _activeThickness = t; Invalidate(); }, "Strichstärke"));
            cx += 26 + pad;
        }
        cx += sep - pad;

                // Undo / Save / OCR / Copy
        cx = DrawActionButton(g, cx, y, btn, "↶", "Rückgängig (Strg+Z)", Undo, _ui.ActionUndoBg);
        cx += pad;
        cx = DrawActionButton(g, cx, y, btn, "💾", "Speichern (Strg+S)", SaveToFile, _ui.ActionSaveBg);
        cx += pad;
        cx = DrawActionButton(g, cx, y, btn, "OCR", "Text kopieren (OCR)", () => _ = RunOcrAsync(), _ocrBusy ? _ui.ActionOcrBusyBg : _ui.ActionOcrBg);
        cx += pad;
        cx = DrawActionButton(g, cx, y, btn, "📋", "Kopieren (Enter / Strg+C)", ConfirmSelection, _ui.ActionCopyBg);
        cx += pad;

        if (pluginEntries.Count > 0)
        {
            cx += 4;
            using var sepPen2 = new Pen(Color.FromArgb(60, 255, 255, 255));
            g.DrawLine(sepPen2, cx, y + 4, cx, y + btn - 4);
            cx += 8;

            string tip = _pluginBusy ? "Plugin läuft..." : "Plugins anzeigen und ausführen";
            cx = DrawActionButtonWide(g, cx, y, pluginBtnW, btn, pluginLabel, tip,
                () => { if (!_pluginBusy) ShowPluginMenu(pluginEntries); },
                _pluginBusy ? _ui.ActionOcrBusyBg : (_ui.Kind == EffectiveTheme.Light ? Color.FromArgb(255, 242, 242, 247) : Color.FromArgb(255, 42, 42, 47)));
            cx += pad;
        }

        DrawHoverTooltip(g);
    }

    private void DrawHoverTooltip(Graphics g)
    {
        if (_hoverEditorHit == null || string.IsNullOrWhiteSpace(_hoverEditorHit.Tooltip)) return;
        string text = _hoverEditorHit.Tooltip;
        using var font = new Font("Segoe UI", 9f);
        var size = g.MeasureString(text, font);
        int padX = 8, padY = 4;
        int w = (int)size.Width + padX * 2;
        int h = (int)size.Height + padY * 2;
        int x = _hoverEditorHit.Rect.Left + (_hoverEditorHit.Rect.Width - w) / 2;
        int y = _editorToolbarRect.Top - h - 8;
        if (y < 4) y = _editorToolbarRect.Bottom + 8;

        var monitor = GetMonitorBoundsLocalForSelection();
        if (x < monitor.Left + 4) x = monitor.Left + 4;
        if (x + w > monitor.Right - 4) x = monitor.Right - w - 4;

        var r = new Rectangle(x, y, w, h);
        using (var bg = new SolidBrush(_ui.TooltipBg))
            g.FillRoundedRectangleCompat(bg, r, 6);
        using (var border = new Pen(_ui.TooltipBorder))
            g.DrawRoundedRectangleCompat(border, r, 6);
        using (var fg = new SolidBrush(_ui.TooltipText))
            g.DrawString(text, font, fg, x + padX, y + padY - 1);
    }
    private int DrawToolButton(Graphics g, int x, int y, int size, string icon, string tooltip, EditorTool tool, bool active)
    {
        var r = new Rectangle(x, y, size, size);
        bool hover = _hoverEditorHit != null && _hoverEditorHit.Rect == r;
        Color bg = active ? _ui.ToolActive : (hover ? _ui.ToolHover : _ui.ToolBg);
        using (var b = new SolidBrush(bg))
            g.FillRoundedRectangleCompat(b, r, 8);
        using (var border = new Pen(active ? _ui.ToolActiveBorder : _ui.PanelBorder, 1f))
            g.DrawRoundedRectangleCompat(border, r, 8);
        string fontName = (icon == "T") ? "Segoe UI" : "Segoe UI Symbol";
        float fontSize = icon == "T" ? 12f : 12f;
        FontStyle fs = icon == "T" ? FontStyle.Bold : FontStyle.Regular;
        using var font = new Font(fontName, fontSize, fs);
        Color fgColor = active ? Color.White : _ui.ToolText;
        using var fg = new SolidBrush(fgColor);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(icon, font, fg, r, sf);
        _editorHits.Add(new EditorHitRegion(r, () => { _activeTool = tool; Invalidate(); }, tooltip));
        return x + size;
    }

    private int DrawActionButton(Graphics g, int x, int y, int size, string icon, string tooltip, Action action, Color bgColor)
    {
        var r = new Rectangle(x, y, size, size);
        bool hover = _hoverEditorHit != null && _hoverEditorHit.Rect == r;
        Color bg = hover ? ControlPaint.Light(bgColor, _ui.Kind == EffectiveTheme.Light ? 0.35f : 0.15f) : bgColor;
        using (var b = new SolidBrush(bg))
            g.FillRoundedRectangleCompat(b, r, 8);
        using (var border = new Pen(_ui.PanelBorder, 1f))
            g.DrawRoundedRectangleCompat(border, r, 8);
        string fontName = icon == "💾" ? "Segoe UI Emoji" : (icon == "OCR" ? "Segoe UI" : "Segoe UI Symbol");
        float fontSize = icon == "💾" ? 11f : (icon == "OCR" ? 8.5f : 12f);
        FontStyle style = icon == "OCR" ? FontStyle.Bold : FontStyle.Regular;
        using var font = new Font(fontName, fontSize, style);
        Color fgColor = ColorLuma(bg) > 160 ? Color.FromArgb(35, 35, 35) : Color.White;
        using var fg = new SolidBrush(fgColor);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(icon, font, fg, r, sf);
        _editorHits.Add(new EditorHitRegion(r, action, tooltip));
        return x + size;
    }

    private static int MeasurePluginButtonWidth(string label)
    {
        using var font = new Font("Segoe UI", 9f, FontStyle.Bold);
        return Math.Max(84, TextRenderer.MeasureText(
            label, font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width + 28);
    }

    private int DrawActionButtonWide(Graphics g, int x, int y, int width, int height, string label, string tooltip, Action action, Color bgColor)
    {
        var r = new Rectangle(x, y, width, height);
        bool hover = _hoverEditorHit != null && _hoverEditorHit.Rect == r;
        Color bg = hover ? ControlPaint.Light(bgColor, _ui.Kind == EffectiveTheme.Light ? 0.08f : 0.18f) : bgColor;
        using (var b = new SolidBrush(bg))
            g.FillRoundedRectangleCompat(b, r, 8);
        using (var border = new Pen(_ui.PanelBorder, 1f))
            g.DrawRoundedRectangleCompat(border, r, 8);
        using var font = new Font("Segoe UI", 9f, FontStyle.Bold);
        Color fgColor = ColorLuma(bg) > 160 ? Color.FromArgb(35, 35, 35) : Color.FromArgb(245, 245, 247);
        using var fg = new SolidBrush(fgColor);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(label, font, fg, r, sf);
        _editorHits.Add(new EditorHitRegion(r, action, tooltip));
        return x + width;
    }

    private static string DynamicPluginIcon(DynamicPlugin plugin)
    {
        var letters = new string(plugin.Name.Where(char.IsLetterOrDigit).ToArray());
        if (letters.Length >= 2) return letters[..2].ToUpperInvariant();
        if (letters.Length == 1) return letters.ToUpperInvariant();
        return "PL";
    }

    private static Color DynamicPluginColor(string id)
    {
        // Consistent CrispSuite plugin badge styling (high-contrast, readable).
        return Color.FromArgb(255, 29, 29, 31); // #1D1D1F
    }

    private sealed record PluginMenuEntry(string Id, string Label, Action Action);

    private sealed class PluginMenuColorTable : ProfessionalColorTable
    {
        private readonly bool _light;
        public PluginMenuColorTable(bool light) { _light = light; UseSystemColors = false; }

        public override Color MenuBorder => _light ? Color.FromArgb(229, 229, 234) : Color.FromArgb(42, 42, 47); // #E5E5EA / #2A2A2F
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => _light ? Color.FromArgb(242, 242, 247) : Color.FromArgb(52, 52, 58);
        public override Color MenuItemSelectedGradientBegin => MenuItemSelected;
        public override Color MenuItemSelectedGradientEnd => MenuItemSelected;
        public override Color MenuItemPressedGradientBegin => MenuItemSelected;
        public override Color MenuItemPressedGradientEnd => MenuItemSelected;
        public override Color ToolStripDropDownBackground => _light ? Color.FromArgb(255, 255, 255) : Color.FromArgb(22, 22, 24);
        public override Color ImageMarginGradientBegin => ToolStripDropDownBackground;
        public override Color ImageMarginGradientMiddle => ToolStripDropDownBackground;
        public override Color ImageMarginGradientEnd => ToolStripDropDownBackground;
        public override Color SeparatorDark => _light ? Color.FromArgb(229, 229, 234) : Color.FromArgb(58, 58, 62);
        public override Color SeparatorLight => SeparatorDark;
    }

    private static List<DynamicPlugin> DeduplicatePlugins(List<DynamicPlugin> plugins)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<DynamicPlugin>(plugins.Count);
        foreach (var p in plugins)
        {
            var key = (p.Id ?? p.Name ?? string.Empty).Trim();
            if (key.Length == 0) key = p.Name ?? string.Empty;
            if (seen.Add(key)) list.Add(p);
        }
        return list;
    }

    private List<PluginMenuEntry> BuildPluginMenuEntries(List<DynamicPlugin> dynamicPlugins)
    {
        var entries = new List<PluginMenuEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dynIds = new HashSet<string>(dynamicPlugins.Select(p => p.Id ?? string.Empty), StringComparer.OrdinalIgnoreCase);

        void Add(string id, string label, Action action)
        {
            if (seen.Add(id)) entries.Add(new PluginMenuEntry(id, label, action));
        }

        // Built-in plugin actions (only when no equivalent dynamic marketplace plugin is active)
        bool hasDynMac = dynIds.Contains("crispshot-macos-frame");
        bool hasDynStudio = dynIds.Contains("crispshot-studio-frame-blur");
        bool hasDynMarkdown = dynIds.Contains("crispshot-markdown-link");
        bool hasDynQr = dynIds.Contains("crispshot-qr-text-extract");

        if (CrispShotPluginRuntime.MacFrameEnabled && !hasDynMac)
            Add("builtin:mac-frame", "macOS Fensterrahmen (umschalten)", () => { CrispShotPluginRuntime.MacFrameEnabled = !CrispShotPluginRuntime.MacFrameEnabled; Invalidate(); });
        if (CrispShotPluginRuntime.StudioFrameEnabled && !hasDynStudio)
            Add("builtin:studio-frame", "Studio Frame aktiv", () => { /* always on when plugin active */ });
        if (CrispShotPluginRuntime.MarkdownLinkEnabled && !hasDynMarkdown)
            Add("builtin:markdown-link", "Markdown-Link kopieren (beim Speichern)", () => { CrispShotPluginRuntime.MarkdownLinkEnabled = !CrispShotPluginRuntime.MarkdownLinkEnabled; Invalidate(); });
        if (CrispShotPluginRuntime.QuickUploadEnabled)
            Add("builtin:quick-upload", _uploadBusy ? "Schnell-Upload läuft..." : "Schnell-Upload & Link teilen", () => _ = RunQuickUploadAsync());
        if (CrispShotPluginRuntime.QrTextExtractEnabled && !hasDynQr)
            Add("builtin:ocr-text", "Text erkennen (OCR)", async () =>
            {
                if (!HasSelection()) return;
                try
                {
                    using var bmp = RenderResult();
                    var text = await CrispShotPluginRuntime.TryExtractTextAsync(bmp);
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        MessageBox.Show(this, "Kein Text erkannt.", "CrispShot", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    try { Clipboard.SetText(text); } catch { }
                    MessageBox.Show(this, $"Text kopiert:\n\n{text}", "CrispShot", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Texterkennung fehlgeschlagen: " + ex.Message, "CrispShot", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            });

        foreach (var plugin in DeduplicatePlugins(dynamicPlugins))
        {
            var target = plugin;
            var name = string.IsNullOrWhiteSpace(plugin.Name) ? (plugin.Id ?? "Plugin") : plugin.Name;
            Add("dyn:" + (plugin.Id ?? name), name, () => _ = RunDynamicPluginAsync(target));
        }

        return entries;
    }

    private void ShowPluginMenu(List<PluginMenuEntry> entries)
    {
        if (entries.Count == 0) return;

        var light = _ui.Kind == EffectiveTheme.Light;
        var menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            ShowCheckMargin = false,
            Padding = new Padding(4),
            BackColor = light ? Color.FromArgb(255, 255, 255) : Color.FromArgb(255, 22, 22, 24),
            ForeColor = light ? Color.FromArgb(28, 28, 30) : Color.FromArgb(245, 245, 247),
            Renderer = new ToolStripProfessionalRenderer(new PluginMenuColorTable(light))
        };
        foreach (var entry in entries)
        {
            var item = new ToolStripMenuItem(entry.Label.Replace("&", "&&"))
            {
                Enabled = !_pluginBusy,
                ForeColor = light ? Color.FromArgb(28, 28, 30) : Color.FromArgb(245, 245, 247),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Regular),
                Padding = new Padding(6, 2, 6, 2)
            };
            var action = entry.Action;
            item.Click += (_, _) =>
            {
                // Defer so the ContextMenuStrip can finish its click/close lifecycle before plugin work
                // (which may dispose/close the overlay) runs.
                if (IsDisposed || Disposing) return;
                BeginInvoke(new Action(() =>
                {
                    if (IsDisposed || Disposing) return;
                    try { action(); } catch (Exception ex) { _notify?.Invoke("Plugin-Fehler: " + ex.Message); }
                }));
            };
            menu.Items.Add(item);
        }

        menu.Closed += (_, _) =>
        {
            // Dispose must not run synchronously inside WinForms' internal click/close handling.
            try
            {
                BeginInvoke(new Action(() =>
                {
                    try { if (!menu.IsDisposed) menu.Dispose(); } catch { }
                }));
            }
            catch
            {
                try { if (!menu.IsDisposed) menu.Dispose(); } catch { }
            }
        };
        var location = PointToClient(Cursor.Position);
        BeginInvoke(new Action(() =>
        {
            try
            {
                if (!IsDisposed && !Disposing) menu.Show(this, location);
                else if (!menu.IsDisposed) menu.Dispose();
            }
            catch
            {
                try { if (!menu.IsDisposed) menu.Dispose(); } catch { }
            }
        }));
    }

    private async Task RunDynamicPluginAsync(DynamicPlugin plugin)
    {
        if (_pluginBusy || !HasSelection()) return;

        CloseTextInput();
        _pluginBusy = true;
        Invalidate();

        Bitmap? result = null;
        try
        {
            result = RenderResult();
            var pluginResult = await CrispShotPluginRuntime.RunDynamicPluginAsync(plugin, result).ConfigureAwait(true);

            if (IsDisposed || Disposing) return;

            switch (pluginResult.Kind)
            {
                case DynamicPluginResultKind.Image:
                    if (!string.IsNullOrWhiteSpace(pluginResult.Value))
                    {
                        LoadImageIntoEditor(pluginResult.Value);
                        _notify?.Invoke($"Plugin '{plugin.Name}': bearbeitetes Bild geladen.");
                    }
                    break;
                case DynamicPluginResultKind.Text:
                    if (!string.IsNullOrWhiteSpace(pluginResult.Value))
                    {
                        TryCopyText(pluginResult.Value);
                        _notify?.Invoke($"Plugin '{plugin.Name}': Text in die Zwischenablage kopiert.");
                    }
                    break;
                case DynamicPluginResultKind.Opened:
                    _notify?.Invoke($"Plugin '{plugin.Name}': geöffnet.");
                    break;
                case DynamicPluginResultKind.Error:
                    MessageBox.Show(this, pluginResult.Message ?? "Plugin-Fehler.", "CrispShot Plugin",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    break;
                default:
                    if (!string.IsNullOrWhiteSpace(pluginResult.Message))
                        _notify?.Invoke(pluginResult.Message);
                    break;
            }
        }
        catch (Exception ex)
        {
            try
            {
                MessageBox.Show(this, "Plugin fehlgeschlagen:\n" + ex.Message, "CrispShot Plugin",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { }
        }
        finally
        {
            result?.Dispose();
            _pluginBusy = false;
            if (!IsDisposed) Invalidate();
        }
    }

    private void LoadImageIntoEditor(string path)
    {
        Bitmap loaded;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var source = new Bitmap(stream);
            loaded = new Bitmap(source);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Bild konnte nicht geladen werden: " + ex.Message, ex);
        }

        if (loaded.Width <= 0 || loaded.Height <= 0)
        {
            loaded.Dispose();
            throw new InvalidOperationException("Das Plugin-Bild ist leer.");
        }

        var oldScreenshot = _screenshot;
        var oldDarkened = _darkened;

        _screenshot = loaded;
        _darkened = CreateDarkened(loaded);

        oldDarkened?.Dispose();
        oldScreenshot?.Dispose();

        _annotations.Clear();
        _currentAnnotation = null;
        _freeformPoints.Clear();
        _hoverAnnotation = null;
        _draggingAnnotation = null;
        _editingAnnotationOriginal = null;
        _mode = ClipMode.Rectangular;
        _selection = new Rectangle(0, 0, loaded.Width, loaded.Height);
        _hasSelectionFinalized = true;
        _editMode = true;

        Invalidate();
    }

    private static void TryCopyText(string text)
    {
        try { Clipboard.SetDataObject(text, copy: true); }
        catch
        {
            try { Clipboard.SetText(text); } catch { }
        }
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;

        if (_editMode)
        {
            // Editor toolbar hit test
            foreach (var hit in _editorHits)
            {
                if (hit.Rect.Contains(e.Location))
                {
                    CloseTextInput();
                    hit.Action();
                    return;
                }
            }

            // Resize handles (before drawing inside selection)
            if (_mode != ClipMode.Freeform)
            {
                var handles = GetHandleRects(GetSelectionBounds());
                for (int i = 0; i < handles.Length; i++)
                {
                    var hitRect = Rectangle.Inflate(handles[i], 4, 4);
                    if (hitRect.Contains(e.Location))
                    {
                        CloseTextInput();
                        _resizingSelection = true;
                        _activeHandleIndex = i;
                        _resizeStartSelection = GetSelectionBounds();
                        _resizeStartMouse = e.Location;
                        return;
                    }
                }
            }

            // Text move/edit behavior
            if (GetSelectionBounds().Contains(e.Location))
            {
                var hitText = HitTestTextAnnotation(e.Location);

                if (_activeTool == EditorTool.Text)
                {
                    if (hitText != null)
                    {
                        CloseTextInput();
                        _draggingAnnotation = hitText;
                        _dragAnnotationOffset = new PointF(e.Location.X - hitText.Position.X, e.Location.Y - hitText.Position.Y);
                        _draggingAnnotationActive = false;
                        _annotationStart = e.Location;
                        return;
                    }

                    BeginTextInput(e.Location);
                    return;
                }

                // For drawing tools, allow moving an existing text only when the tool is Text (handled above).
                CloseTextInput();
                _drawingAnnotation = true;
                _annotationStart = e.Location;
                _currentAnnotation = CreateAnnotation(_activeTool, e.Location);
                Invalidate();
            }
            else
            {
                CloseTextInput();
            }
            return;
        }

        // Selection phase: toolbar hit test (must take precedence over window selection under the toolbar)
        if (_closeButtonRect.Contains(e.Location))
        {
            Cancel();
            return;
        }

        for (int i = 0; i < _modeButtons.Length; i++)
        {
            if (_modeButtons[i].Contains(e.Location))
            {
                var mode = _modeValues[i];
                if (mode == ClipMode.Fullscreen)
                {
                    // Capture the monitor where the toolbar/mouse currently is.
                    _mode = ClipMode.Fullscreen;
                    _dragging = false;
                    _freeformPoints.Clear();
                    _hoveredWindow = Rectangle.Empty;
                    _selection = GetMonitorRectLocal(e.Location);
                    Invalidate();
                    FinalizeSelection();
                    return;
                }

                SetMode(mode);
                return;
            }
        }

        if (_mode == ClipMode.Fullscreen)
        {
            // In fullscreen mode, clicking a monitor captures that monitor.
            _selection = GetMonitorRectLocal(e.Location);
            Invalidate();
            FinalizeSelection();
            return;
        }

        if (_mode == ClipMode.Window)
        {
            // Do not select windows under the toolbar.
            if (_toolbarRect.Contains(e.Location)) return;

            var win = GetWindowRectAtScreenPoint(ClientToScreenPoint(e.Location));
            if (win.Width > 2 && win.Height > 2)
            {
                _selection = VirtualToLocal(win);
                Invalidate();
                FinalizeSelection();
            }
            return;
        }

        _dragging = true;
        _start = e.Location;
        _current = e.Location;
        if (_mode == ClipMode.Freeform)
        {
            _freeformPoints.Clear();
            _freeformPoints.Add(e.Location);
        }
        else
        {
            _selection = Rectangle.Empty;
        }
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        _lastMouse = e.Location;

        if (!_editMode)
        {
            int newHover = -1;
            for (int i = 0; i < _modeButtons.Length; i++)
            {
                if (_modeButtons[i].Contains(e.Location)) { newHover = i; break; }
            }
            bool newHoverClose = _closeButtonRect.Contains(e.Location);
            if (newHover != _hoverModeIndex || newHoverClose != _hoverClose)
            {
                _hoverModeIndex = newHover;
                _hoverClose = newHoverClose;
                Invalidate();
            }
        }

        if (_editMode)
        {
            _lastMouse = e.Location;
            UpdateEditorHover(e.Location);

            if (_resizingSelection && _activeHandleIndex >= 0)
            {
                ApplySelectionResize(e.Location);
                Invalidate();
                return;
            }

            if (_draggingAnnotation != null)
            {
                int dx = Math.Abs(e.Location.X - _annotationStart.X);
                int dy = Math.Abs(e.Location.Y - _annotationStart.Y);
                if (dx > 3 || dy > 3) _draggingAnnotationActive = true;
                if (_draggingAnnotationActive)
                {
                    RectangleF oldBounds = _draggingAnnotation.BoundsLocal;
                    float nx = e.Location.X - _dragAnnotationOffset.X;
                    float ny = e.Location.Y - _dragAnnotationOffset.Y;
                    var sel = GetSelectionBounds();
                    nx = Math.Max(sel.Left, Math.Min(sel.Right - 10, nx));
                    ny = Math.Max(sel.Top, Math.Min(sel.Bottom - 10, ny));
                    _draggingAnnotation.Position = new PointF(nx, ny);
                    _draggingAnnotation.RecomputeBounds();
                    Cursor = Cursors.SizeAll;
                    InvalidateRectUnion(Rectangle.Ceiling(oldBounds), Rectangle.Ceiling(_draggingAnnotation.BoundsLocal), 24);
                }
                return;
            }

            if (_drawingAnnotation && _currentAnnotation != null)
            {
                UpdateAnnotation(_currentAnnotation, e.Location);
                Invalidate();
                return;
            }

            // Cursor feedback / text hover
            bool overHandle = false;
            if (_mode != ClipMode.Freeform)
            {
                var handles = GetHandleRects(GetSelectionBounds());
                for (int i = 0; i < handles.Length; i++)
                {
                    if (Rectangle.Inflate(handles[i], 4, 4).Contains(e.Location))
                    {
                        Cursor = CursorForHandle(i);
                        overHandle = true;
                        break;
                    }
                }
            }

            TextAnnotation? hoverText = null;
            if (!overHandle && !_editorToolbarRect.Contains(e.Location) && GetSelectionBounds().Contains(e.Location))
            {
                hoverText = HitTestTextAnnotation(e.Location);
            }

            if (hoverText != _hoverAnnotation)
            {
                _hoverAnnotation = hoverText;
                Invalidate();
            }

            if (!overHandle)
            {
                if (_activeTool == EditorTool.Text && hoverText != null)
                    Cursor = Cursors.SizeAll;
                else if (GetSelectionBounds().Contains(e.Location))
                    Cursor = _activeTool == EditorTool.Text ? Cursors.IBeam : Cursors.Cross;
                else
                    Cursor = Cursors.Default;
            }
            return;
        }

        if (_mode == ClipMode.Window && !_dragging)
        {
            // Do not highlight windows under the toolbar; toolbar clicks have precedence.
            if (_toolbarRect.Contains(e.Location))
            {
                if (!_hoveredWindow.IsEmpty)
                {
                    _hoveredWindow = Rectangle.Empty;
                    Invalidate();
                }
                return;
            }

            var win = GetWindowRectAtScreenPoint(ClientToScreenPoint(e.Location));
            var local = VirtualToLocal(win);
            if (local != _hoveredWindow)
            {
                var old = _hoveredWindow;
                _hoveredWindow = local;
                InvalidateRectUnion(old, _hoveredWindow, 70);
            }
            return;
        }

        if (!_dragging) return;
        _current = e.Location;
        if (_mode == ClipMode.Freeform)
        {
            Point last = _freeformPoints.Count > 0 ? _freeformPoints[_freeformPoints.Count - 1] : e.Location;
            _freeformPoints.Add(e.Location);
            var dirty = Rectangle.FromLTRB(Math.Min(last.X, e.Location.X) - 24, Math.Min(last.Y, e.Location.Y) - 24, Math.Max(last.X, e.Location.X) + 24, Math.Max(last.Y, e.Location.Y) + 24);
            Invalidate(InflateClamp(dirty, 0));
        }
        else
        {
            var old = _selection;
            _selection = NormalizeRect(_start, _current);
            InvalidateRectUnion(old, _selection, 70);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        if (_editMode)
        {
            if (_resizingSelection)
            {
                _resizingSelection = false;
                _activeHandleIndex = -1;
                Invalidate();
                return;
            }

            if (_draggingAnnotation != null)
            {
                var ann = _draggingAnnotation;
                bool moved = _draggingAnnotationActive;
                _draggingAnnotation = null;
                _draggingAnnotationActive = false;
                if (moved)
                {
                    ann.RecomputeBounds();
                    Invalidate();
                }
                // If not moved, a double-click will open edit; single click just selects/nothing.
                return;
            }

            if (_drawingAnnotation && _currentAnnotation != null)
            {
                UpdateAnnotation(_currentAnnotation, e.Location);
                if (_currentAnnotation.IsValid())
                    _annotations.Add(_currentAnnotation);
                _currentAnnotation = null;
                _drawingAnnotation = false;
                Invalidate();
            }
            return;
        }

        if (!_dragging) return;
        _dragging = false;

        if (_mode == ClipMode.Freeform)
        {
            if (_freeformPoints.Count > 2)
            {
                using var path = new GraphicsPath();
                path.AddLines(_freeformPoints.ToArray());
                path.CloseFigure();
                var bounds = Rectangle.Ceiling(path.GetBounds());
                _selection = bounds;
                Invalidate();
                FinalizeSelection();
            }
            else
            {
                _freeformPoints.Clear();
                Invalidate();
            }
        }
        else
        {
            _selection = NormalizeRect(_start, _current);
            Invalidate();
            if (_selection.Width > 2 && _selection.Height > 2)
            {
                FinalizeSelection();
            }
        }
    }

    private void FinalizeSelection()
    {
        if (!HasSelection()) return;

        // Clamp selection to screenshot bounds
        if (_mode != ClipMode.Freeform)
        {
            _selection = Rectangle.Intersect(_selection, new Rectangle(0, 0, _screenshot.Width, _screenshot.Height));
            if (_selection.Width <= 0 || _selection.Height <= 0) return;
        }
        else
        {
            using var path = new GraphicsPath();
            path.AddLines(_freeformPoints.ToArray());
            path.CloseFigure();
            _selection = Rectangle.Ceiling(path.GetBounds());
            _selection = Rectangle.Intersect(_selection, new Rectangle(0, 0, _screenshot.Width, _screenshot.Height));
            if (_selection.Width <= 0 || _selection.Height <= 0) return;
        }

        if (_quickCopyMode)
        {
            ConfirmSelection();
            return;
        }

        _hasSelectionFinalized = true;
        _editMode = true;
        _dragging = false;
        _hoveredWindow = Rectangle.Empty;
        Cursor = Cursors.Cross;
        Invalidate();
    }

    private Rectangle GetSelectionBounds()
    {
        return Rectangle.Intersect(_selection, new Rectangle(0, 0, _screenshot.Width, _screenshot.Height));
    }
    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (!_editMode || e.Button != MouseButtons.Left) return;
        if (_editorToolbarRect.Contains(e.Location)) return;
        if (!GetSelectionBounds().Contains(e.Location)) return;

        var hitText = HitTestTextAnnotation(e.Location);
        if (hitText != null)
        {
            // Close any pending drag/new input before editing existing text.
            _draggingAnnotation = null;
            _draggingAnnotationActive = false;
            CloseTextInput();
            BeginTextInput(hitText.Position, hitText);
        }
    }

    private void ApplySelectionResize(Point mouse)
    {
        if (!_resizingSelection || _activeHandleIndex < 0) return;
        int dx = mouse.X - _resizeStartMouse.X;
        int dy = mouse.Y - _resizeStartMouse.Y;
        Rectangle r = _resizeStartSelection;

        switch (_activeHandleIndex)
        {
            case 0: r = Rectangle.FromLTRB(r.Left + dx, r.Top + dy, r.Right, r.Bottom); break; // NW
            case 1: r = Rectangle.FromLTRB(r.Left, r.Top + dy, r.Right, r.Bottom); break;      // N
            case 2: r = Rectangle.FromLTRB(r.Left, r.Top + dy, r.Right + dx, r.Bottom); break;  // NE
            case 3: r = Rectangle.FromLTRB(r.Left, r.Top, r.Right + dx, r.Bottom); break;       // E
            case 4: r = Rectangle.FromLTRB(r.Left, r.Top, r.Right + dx, r.Bottom + dy); break;  // SE
            case 5: r = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom + dy); break;       // S
            case 6: r = Rectangle.FromLTRB(r.Left + dx, r.Top, r.Right, r.Bottom + dy); break;  // SW
            case 7: r = Rectangle.FromLTRB(r.Left + dx, r.Top, r.Right, r.Bottom); break;       // W
        }

        r = NormalizeRect(new Point(r.Left, r.Top), new Point(r.Right, r.Bottom));
        r.Intersect(new Rectangle(0, 0, _screenshot.Width, _screenshot.Height));
        if (r.Width < 10 || r.Height < 10) return;
        _selection = r;
    }

    private void UpdateEditorHover(Point location)
    {
        EditorHitRegion? hit = null;
        foreach (var h in _editorHits)
        {
            if (h.Rect.Contains(location)) { hit = h; break; }
        }
        if (!ReferenceEquals(hit, _hoverEditorHit))
        {
            _hoverEditorHit = hit;
            _hoverTooltip = hit?.Tooltip;
            Invalidate();
        }
    }

    private TextAnnotation? HitTestTextAnnotation(Point location)
    {
        for (int i = _annotations.Count - 1; i >= 0; i--)
        {
            if (_annotations[i] is TextAnnotation ta)
            {
                var b = ta.BoundsLocal;
                if (b.Width <= 1 || b.Height <= 1)
                {
                    Size s = TextRenderUtil.MeasureTextMixed(string.IsNullOrEmpty(ta.Text) ? " " : ta.Text, ta.FontSize, FontStyle.Bold);
                    b = new RectangleF(ta.Position.X, ta.Position.Y, s.Width, s.Height);
                }
                b.Inflate(6, 4);
                if (b.Contains(location)) return ta;
            }
        }
        return null;
    }

    private void DrawTextHoverFrame(Graphics g)
    {
        if (!_editMode || _hoverAnnotation == null || _textInput != null) return;
        if (_activeTool != EditorTool.Text) return;
        if (_editorToolbarRect.Contains(_lastMouse)) return;
        var b = _hoverAnnotation.BoundsLocal;
        if (b.Width <= 0 || b.Height <= 0) return;
        b.Inflate(4, 3);
        using var pen = new Pen(Color.FromArgb(180, 90, 160, 255), 1f) { DashStyle = DashStyle.Dash };
        g.DrawRectangle(pen, b.X, b.Y, b.Width, b.Height);
    }

    private void DrawLiveTextInput(Graphics g)
    {
        if (_textInput == null) return;

        string text = _textInput.Text ?? string.Empty;
        float fontSize = Math.Max(12f, 12f + _activeThickness * 3f);
        using var refFont = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Point);
        PointF p = new PointF(_textInputLocation.X, _textInputLocation.Y);

        // Measure text for frame/caret.
        string measureText = text.Length == 0 ? "Text eingeben..." : text;
        Size textSize = text.Length == 0
            ? TextRenderer.MeasureText(g, measureText, refFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix)
            : TextRenderUtil.MeasureTextMixed(g, measureText, fontSize, FontStyle.Bold);
        int caretIndex = Math.Clamp(_textInput.SelectionStart, 0, text.Length);
        string beforeCaret = text.Substring(0, caretIndex);
        int caretX = 0;
        if (beforeCaret.Length > 0)
        {
            Size beforeSize = TextRenderUtil.MeasureTextMixed(g, beforeCaret, fontSize, FontStyle.Bold);
            caretX = beforeSize.Width;
        }

        int lineHeight = Math.Max(refFont.Height, textSize.Height);
        RectangleF frame = new RectangleF(p.X - 3, p.Y - 2, Math.Max(40, textSize.Width + 10), Math.Max(lineHeight + 4, textSize.Height + 6));

        // Dashed frame
        using (var frameBg = new SolidBrush(Color.FromArgb(40, 0, 0, 0)))
            g.FillRectangle(frameBg, frame);
        using (var dashPen = new Pen(Color.FromArgb(180, 255, 255, 255), 1f) { DashStyle = DashStyle.Dash })
            g.DrawRectangle(dashPen, frame.X, frame.Y, frame.Width, frame.Height);

        // Draw text with shadow/outline like final annotation.
        Color annColor = EnsureOpaque(_activeColor);
        Color back = GetTextInputBackColor(Point.Round(_textInputLocation));
        if (ColorLuma(annColor) > 160 && ColorLuma(back) > 160) annColor = Color.FromArgb(30, 30, 30);
        if (ColorLuma(annColor) < 90 && ColorLuma(back) < 90) annColor = Color.FromArgb(245, 245, 245);

        if (text.Length > 0)
        {
            Color shadow = Color.FromArgb(210, 0, 0, 0);
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0) continue;
                    TextRenderUtil.DrawTextMixed(g, text, fontSize, FontStyle.Bold, shadow, new PointF(p.X + dx, p.Y + dy));
                }
            }
            TextRenderUtil.DrawTextMixed(g, text, fontSize, FontStyle.Bold, annColor, p);
        }
        else
        {
            // Placeholder hint
            using var hintBrush = new SolidBrush(Color.FromArgb(160, 255, 255, 255));
            using var hintFont = new Font("Segoe UI", Math.Max(10f, fontSize * 0.7f), FontStyle.Italic, GraphicsUnit.Point);
            g.DrawString("Text eingeben...", hintFont, hintBrush, p);
        }

        // Caret
        if (_caretVisible)
        {
            float cx = p.X + caretX;
            using var caretPen = new Pen(annColor, 1.5f);
            g.DrawLine(caretPen, cx, p.Y + 1, cx, p.Y + lineHeight - 1);
        }
    }

    private void BeginTextInput(PointF location, TextAnnotation? existing = null)
    {
        CloseTextInput();

        _editingAnnotationOriginal = existing;
        _textInputLocation = location;
        if (existing != null)
        {
            _activeColor = existing.Color;
            _activeThickness = existing.Thickness;
            _textInputLocation = existing.Position;
            _annotations.Remove(existing); // remove while editing; restored on cancel or replaced on commit
        }

        float fontSize = Math.Max(12f, 12f + _activeThickness * 3f);
        Color textBack = GetTextInputBackColor(Point.Round(_textInputLocation));
        Color textFore = EnsureOpaque(_activeColor);
        if (ColorLuma(textFore) > 160 && ColorLuma(textBack) > 160) textFore = Color.FromArgb(30, 30, 30);
        if (ColorLuma(textFore) < 90 && ColorLuma(textBack) < 90) textFore = Color.FromArgb(245, 245, 245);

        _textInput = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = textBack,
            ForeColor = textFore,
            Font = TextRenderUtil.CreateFontForText(existing?.Text ?? string.Empty, fontSize, FontStyle.Bold),
            Location = new Point(-10000, -10000),
            Size = new Size(1, 1),
            TabStop = false,
            AcceptsReturn = false,
            Text = existing?.Text ?? string.Empty
        };
        _textInput.TextChanged += (_, _) =>
        {
            if (_textInput == null) return;
            var desired = TextRenderUtil.CreateFontForText(_textInput.Text, fontSize, FontStyle.Bold);
            if (!string.Equals(_textInput.Font?.FontFamily?.Name, desired.FontFamily?.Name, StringComparison.OrdinalIgnoreCase)
                || _textInput.Font?.Style != desired.Style)
            {
                var old = _textInput.Font;
                _textInput.Font = desired;
                old?.Dispose();
            }
            else
            {
                desired.Dispose();
            }
            Invalidate();
        };
        _textInput.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                CancelTextInput();
            }
            else if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                CloseTextInput();
            }
        };
        _textInput.KeyUp += (_, _) => Invalidate();
        _textInput.LostFocus += (_, _) =>
        {
            if (_textInput != null && !IsDisposed)
                CloseTextInput();
        };
        Controls.Add(_textInput);
        _textInput.BringToFront();
        _textInput.Focus();
        _textInput.SelectionStart = _textInput.TextLength;
        _textInput.SelectionLength = 0;

        _caretVisible = true;
        _caretTimer?.Dispose();
        _caretTimer = new System.Windows.Forms.Timer { Interval = 500 };
        _caretTimer.Tick += (_, _) => { _caretVisible = !_caretVisible; if (_textInput != null) Invalidate(); };
        _caretTimer.Start();
        Invalidate();
    }
    private void CommitTextInput()
    {
        if (_textInput == null) return;
        string text = _textInput.Text;
        var input = _textInput;
        _textInput = null;
        _caretTimer?.Stop();
        _caretTimer?.Dispose();
        _caretTimer = null;
        _caretVisible = true;
        if (Controls.Contains(input)) Controls.Remove(input);
        input.Dispose();

        if (!string.IsNullOrWhiteSpace(text))
        {
            Color annColor = EnsureOpaque(_activeColor);
            Color back = GetTextInputBackColor(Point.Round(_textInputLocation));
            if (ColorLuma(annColor) > 160 && ColorLuma(back) > 160) annColor = Color.FromArgb(30, 30, 30);
            if (ColorLuma(annColor) < 90 && ColorLuma(back) < 90) annColor = Color.FromArgb(245, 245, 245);
            _annotations.Add(new TextAnnotation(annColor, _activeThickness, _textInputLocation, text.TrimEnd()));
        }
        else if (_editingAnnotationOriginal != null)
        {
            // Empty text while editing existing = delete it (no restore)
        }
        _editingAnnotationOriginal = null;
        try { Activate(); Focus(); } catch { }
        Invalidate();
    }
    private void CancelTextInput()
    {
        if (_textInput == null) return;
        var input = _textInput;
        _textInput = null;
        _caretTimer?.Stop();
        _caretTimer?.Dispose();
        _caretTimer = null;
        _caretVisible = true;
        if (Controls.Contains(input)) Controls.Remove(input);
        input.Dispose();

        // Restore original if we were editing an existing annotation.
        if (_editingAnnotationOriginal != null)
        {
            _annotations.Add(_editingAnnotationOriginal);
            _editingAnnotationOriginal = null;
        }
        try { Activate(); Focus(); } catch { }
        Invalidate();
    }

    private void CloseTextInput()
    {
        if (_textInput == null) return;
        if (string.IsNullOrWhiteSpace(_textInput.Text))
            CancelTextInput();
        else
            CommitTextInput();
    }
    private Annotation CreateAnnotation(EditorTool tool, Point p)
    {
        return tool switch
        {
            EditorTool.Pen => new PenAnnotation(_activeColor, _activeThickness, p),
            EditorTool.Arrow => new ArrowAnnotation(_activeColor, _activeThickness, p, p),
            EditorTool.Rect => new RectAnnotation(_activeColor, _activeThickness, p, p),
            EditorTool.Pixelate => new PixelateAnnotation(p, p),
            EditorTool.Text => new PenAnnotation(_activeColor, _activeThickness, p), // unused fallback
            _ => new PenAnnotation(_activeColor, _activeThickness, p)
        };
    }

    private static void UpdateAnnotation(Annotation ann, Point p)
    {
        switch (ann)
        {
            case PenAnnotation pen:
                pen.Points.Add(p);
                break;
            case ArrowAnnotation arrow:
                arrow.End = p;
                break;
            case RectAnnotation rect:
                rect.End = p;
                break;
            case PixelateAnnotation pix:
                pix.End = p;
                break;
        }
    }

    private void DrawAnnotations(Graphics g, bool preview)
    {
        foreach (var ann in _annotations)
            ann.Draw(g, _screenshot, preview ? Point.Empty : new Point(_selection.Left, _selection.Top), preview);
        if (_currentAnnotation != null)
            _currentAnnotation.Draw(g, _screenshot, preview ? Point.Empty : new Point(_selection.Left, _selection.Top), preview);
    }

    private void Undo()
    {
        if (_annotations.Count == 0) return;
        _annotations.RemoveAt(_annotations.Count - 1);
        Invalidate();
    }

    private Bitmap RenderResult()
    {
        Bitmap? result = null;
        var sel = GetSelectionBounds();
        if (sel.Width <= 0 || sel.Height <= 0) throw new InvalidOperationException("Keine Auswahl.");

        if (_mode == ClipMode.Freeform && _freeformPoints.Count > 2)
        {
            using var path = new GraphicsPath();
            path.AddLines(_freeformPoints.ToArray());
            path.CloseFigure();
            var bounds = Rectangle.Ceiling(path.GetBounds());
            bounds = Rectangle.Intersect(bounds, new Rectangle(0, 0, _screenshot.Width, _screenshot.Height));
            if (bounds.Width <= 0 || bounds.Height <= 0) throw new InvalidOperationException("Keine Auswahl.");
            result = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
            try
            {
                using (var g = Graphics.FromImage(result))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    var state = g.Save();
                    g.TranslateTransform(-bounds.Left, -bounds.Top);
                    g.SetClip(path);
                    g.DrawImageUnscaled(_screenshot, 0, 0);
                    // Draw annotations in local coords, then translated by -bounds
                    foreach (var ann in _annotations)
                        ann.Draw(g, _screenshot, Point.Empty, false);
                    g.Restore(state);
                }
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }
        else
        {
            result = new Bitmap(sel.Width, sel.Height, PixelFormat.Format32bppArgb);
            try
            {
                using (var g = Graphics.FromImage(result))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.DrawImage(_screenshot, new Rectangle(0, 0, sel.Width, sel.Height), sel, GraphicsUnit.Pixel);
                    foreach (var ann in _annotations)
                        ann.Draw(g, _screenshot, new Point(sel.Left, sel.Top), false);
                }
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }
    }

    private void ConfirmSelection()
    {
        if (!HasSelection()) return;
        Bitmap? result = null;
        Bitmap? framed = null;
        try
        {
            result = RenderResult();
            var toCopy = result;
            if (CrispShotPluginRuntime.StudioFrameEnabled)
            {
                framed = CrispShotPluginRuntime.ApplyStudioFrame(result);
                toCopy = framed;
                CopyToClipboardWithRetry(toCopy);
                _notify?.Invoke("Screenshot (Studio Frame) in Zwischenablage kopiert.");
            }
            else if (CrispShotPluginRuntime.MacFrameEnabled)
            {
                framed = CrispShotPluginRuntime.ApplyMacFrame(result);
                toCopy = framed;
                CopyToClipboardWithRetry(toCopy);
                _notify?.Invoke("Screenshot (macOS Frame) in Zwischenablage kopiert.");
            }
            else
            {
                CopyToClipboardWithRetry(toCopy);
                _notify?.Invoke("Screenshot in Zwischenablage kopiert.");
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Kopieren fehlgeschlagen: " + ex.Message, "CrispShot", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            framed?.Dispose();
            result?.Dispose();
            CloseImmediately();
        }
    }

    private async Task RunQuickUploadAsync()
    {
        if (_uploadBusy || !HasSelection()) return;
        CloseTextInput();
        _uploadBusy = true;
        Invalidate();
        Bitmap? result = null;
        Bitmap? framed = null;
        try
        {
            var s = _settings.Upload ?? new UploadSettings();
            try { UploadService.Validate(s); }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    ex.Message + "\n\nBitte in den Einstellungen unter 'Upload konfigurieren...' ein Ziel hinterlegen.",
                    "CrispShot Upload", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            result = RenderResult();
            Bitmap toUpload = result;
            if (CrispShotPluginRuntime.StudioFrameEnabled)
            {
                framed = CrispShotPluginRuntime.ApplyStudioFrame(result);
                toUpload = framed;
            }
            else if (CrispShotPluginRuntime.MacFrameEnabled)
            {
                framed = CrispShotPluginRuntime.ApplyMacFrame(result);
                toUpload = framed;
            }

            using var ms = new MemoryStream();
            toUpload.Save(ms, ImageFormat.Png);
            byte[] pngBytes = ms.ToArray();
            string fileName = $"CrispShot_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.png";

            _notify?.Invoke("Upload laeuft...");
            var upload = await UploadService.UploadPngAsync(s, pngBytes, fileName).ConfigureAwait(true);
            if (!upload.Success)
            {
                MessageBox.Show(this, "Upload fehlgeschlagen:\n" + (upload.Error ?? "Unbekannter Fehler"),
                    "CrispShot Upload", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (s.CopyLinkToClipboard && !string.IsNullOrWhiteSpace(upload.Url))
            {
                try { Clipboard.SetDataObject(upload.Url!, copy: true); } catch { try { Clipboard.SetText(upload.Url!); } catch { } }
            }

            _notify?.Invoke(s.CopyLinkToClipboard
                ? "Link kopiert: " + ShortUrl(upload.Url)
                : "Upload erfolgreich: " + ShortUrl(upload.Url));
            CloseImmediately();
        }
        catch (Exception ex)
        {
            try { MessageBox.Show(this, "Upload fehlgeschlagen:\n" + ex.Message, "CrispShot Upload", MessageBoxButtons.OK, MessageBoxIcon.Error); } catch { }
        }
        finally
        {
            framed?.Dispose();
            result?.Dispose();
            _uploadBusy = false;
            if (!IsDisposed)
            {
                try { Invalidate(); } catch { }
            }
        }
    }

    private static string ShortUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        url = url.Trim();
        return url.Length <= 72 ? url : url[..69] + "...";
    }

    private async Task RunOcrAsync()
    {
        if (_ocrBusy || !HasSelection()) return;
        CloseTextInput();
        _ocrBusy = true;
        Invalidate();
        Bitmap? result = null;
        try
        {
            result = RenderResult();

            var engine = CreateOcrEngine();
            if (engine == null)
            {
                _notify?.Invoke("OCR nicht verfügbar (keine Sprachdaten).");
                return;
            }

            string text = (await RecognizeTextAsync(engine, result)).Trim();

            // Small text is often missed by the Windows OCR engine: retry once, upscaled.
            if (string.IsNullOrWhiteSpace(text) && result.Width * 2 <= 4000 && result.Height * 2 <= 4000)
            {
                using var upscaled = new Bitmap(result.Width * 2, result.Height * 2);
                using (var g = Graphics.FromImage(upscaled))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(result, 0, 0, upscaled.Width, upscaled.Height);
                }
                text = (await RecognizeTextAsync(engine, upscaled)).Trim();
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                _notify?.Invoke("Kein Text im Screenshot erkannt.");
                return;
            }

            CopyTextToClipboardWithRetry(text);
            _notify?.Invoke("Text aus Screenshot in Zwischenablage kopiert.");
            CloseImmediately();
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                MessageBox.Show(this, "OCR fehlgeschlagen: " + ex.Message, "CrispShot", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        finally
        {
            result?.Dispose();
            _ocrBusy = false;
            if (!IsDisposed) Invalidate();
        }
    }

    private static Windows.Media.Ocr.OcrEngine? CreateOcrEngine()
    {
        var engine = Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine != null) return engine;

        foreach (var language in Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages)
        {
            engine = Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(language);
            if (engine != null) return engine;
        }

        foreach (string tag in new[] { "en-US", "de-DE" })
        {
            engine = Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language(tag));
            if (engine != null) return engine;
        }

        return null;
    }

    private static async Task<string> RecognizeTextAsync(Windows.Media.Ocr.OcrEngine engine, Bitmap bitmap)
    {
        using var softwareBitmap = CreateSoftwareBitmap(bitmap);
        var ocrResult = await engine.RecognizeAsync(softwareBitmap);
        return ocrResult?.Text ?? string.Empty;
    }

    private static Windows.Graphics.Imaging.SoftwareBitmap CreateSoftwareBitmap(Bitmap bitmap)
    {
        var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        BitmapData? data = null;
        try
        {
            data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            int size = Math.Abs(data.Stride) * data.Height;
            byte[] bytes = new byte[size];
            Marshal.Copy(data.Scan0, bytes, 0, size);

            int expectedStride = bitmap.Width * 4;
            byte[] pixels;

            if (data.Stride == expectedStride)
            {
                pixels = bytes;
            }
            else if (data.Stride > 0)
            {
                // Positive stride but padded - compact to contiguous rows.
                pixels = new byte[expectedStride * bitmap.Height];
                for (int y = 0; y < bitmap.Height; y++)
                {
                    Buffer.BlockCopy(bytes, y * data.Stride, pixels, y * expectedStride, expectedStride);
                }
            }
            else
            {
                // Rare bottom-up bitmap: flip to top-down contiguous rows.
                int srcStride = -data.Stride;
                pixels = new byte[expectedStride * bitmap.Height];
                for (int y = 0; y < bitmap.Height; y++)
                {
                    int srcRow = (bitmap.Height - 1 - y) * srcStride;
                    Buffer.BlockCopy(bytes, srcRow, pixels, y * expectedStride, expectedStride);
                }
            }

            var ibuffer = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(pixels);
            var softwareBitmap = Windows.Graphics.Imaging.SoftwareBitmap.CreateCopyFromBuffer(
                ibuffer,
                Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
                bitmap.Width,
                bitmap.Height,
                Windows.Graphics.Imaging.BitmapAlphaMode.Ignore);
            return softwareBitmap;
        }
        finally
        {
            if (data != null) bitmap.UnlockBits(data);
        }
    }

    private static void CopyTextToClipboardWithRetry(string text)
    {
        int[] delaysMs = [20, 30, 40, 50, 60, 70, 80, 90, 100, 100, 100, 100];
        Exception? last = null;
        for (int attempt = 0; attempt < delaysMs.Length; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(text, copy: true);
                return;
            }
            catch (ExternalException ex)
            {
                last = ex;
                try { Application.DoEvents(); } catch { }
                Thread.Sleep(delaysMs[attempt]);
            }
        }
        for (int attempt = 0; attempt < delaysMs.Length; attempt++)
        {
            try
            {
                Clipboard.Clear();
                Clipboard.SetText(text);
                return;
            }
            catch (ExternalException ex)
            {
                last = ex;
                try { Application.DoEvents(); } catch { }
                Thread.Sleep(delaysMs[attempt]);
            }
        }
        throw last ?? new ExternalException("Clipboard set failed.");
    }

    private void SaveToFile()
    {
        if (!HasSelection()) return;
        Bitmap? result = null;
        Bitmap? framed = null;
        try
        {
            result = RenderResult();
            Bitmap toSave = result;
            if (CrispShotPluginRuntime.StudioFrameEnabled)
            {
                framed = CrispShotPluginRuntime.ApplyStudioFrame(result);
                toSave = framed;
            }
            else if (CrispShotPluginRuntime.MacFrameEnabled)
            {
                framed = CrispShotPluginRuntime.ApplyMacFrame(result);
                toSave = framed;
            }
            string folder = _settings.ResolveSaveFolder();
            Directory.CreateDirectory(folder);

            string timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
            string path = Path.Combine(folder, $"Screenshot_{timestamp}.png");
            int i = 1;
            while (File.Exists(path))
            {
                path = Path.Combine(folder, $"Screenshot_{timestamp}_{i}.png");
                i++;
            }

            toSave.Save(path, ImageFormat.Png);
            if (CrispShotPluginRuntime.MarkdownLinkEnabled)
            {
                CrispShotPluginRuntime.CopyMarkdownLink(path);
                _notify?.Invoke($"Gespeichert + Markdown-Link kopiert: {Path.GetFileName(path)}");
            }
            else
            {
                _notify?.Invoke($"Screenshot gespeichert: {Path.GetFileName(path)}");
            }
            CloseImmediately();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Speichern fehlgeschlagen: " + ex.Message, "CrispShot", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            framed?.Dispose();
            result?.Dispose();
        }
    }

    private static void CopyToClipboardWithRetry(Bitmap bitmap)
    {
        // 12 attempts with increasing delay (20 ms to 100 ms).
        int[] delaysMs = [20, 30, 40, 50, 60, 70, 80, 90, 100, 100, 100, 100];
        Exception? last = null;

        for (int attempt = 0; attempt < delaysMs.Length; attempt++)
        {
            try
            {
                TrySetClipboardDataObject(bitmap);
                return;
            }
            catch (ExternalException ex)
            {
                // Clipboard busy (e.g. CLIPBRD_E_CANT_OPEN) - pump messages and retry.
                last = ex;
                try { Application.DoEvents(); } catch { /* best effort */ }
                Thread.Sleep(delaysMs[attempt]);
            }
        }

        // Fallback: direct SetImage if DataObject path keeps failing.
        for (int attempt = 0; attempt < delaysMs.Length; attempt++)
        {
            try
            {
                Clipboard.Clear();
                Clipboard.SetImage(bitmap);
                return;
            }
            catch (ExternalException ex)
            {
                last = ex;
                try { Application.DoEvents(); } catch { /* best effort */ }
                Thread.Sleep(delaysMs[attempt]);
            }
        }

        throw last ?? new ExternalException("Clipboard set failed.");
    }

    private static void TrySetClipboardDataObject(Bitmap bitmap)
    {
        var data = new DataObject();
        // Bitmap for apps that expect CF_BITMAP / DIB.
        data.SetImage(bitmap);

        // PNG for apps that prefer PNG (preserves transparency for freeform).
        // Keep the PNG bytes/stream alive until SetDataObject(copy: true) completes.
        using var pngEncodeStream = new MemoryStream();
        bitmap.Save(pngEncodeStream, ImageFormat.Png);
        byte[] pngBytes = pngEncodeStream.ToArray();
        using var pngStream = new MemoryStream(pngBytes, writable: false);
        data.SetData("PNG", false, pngStream);

        // copy: true flushes via OleFlushClipboard(), so data survives after this form closes/disposes.
        Clipboard.SetDataObject(data, copy: true);
    }
    private void InvalidateRectUnion(Rectangle a, Rectangle b, int inflate)
    {
        if (a.Width <= 0 && a.Height <= 0) { Invalidate(InflateClamp(b, inflate)); return; }
        if (b.Width <= 0 && b.Height <= 0) { Invalidate(InflateClamp(a, inflate)); return; }
        Invalidate(InflateClamp(Rectangle.Union(a, b), inflate));
    }

    private Rectangle InflateClamp(Rectangle r, int inflate)
    {
        r.Inflate(inflate, inflate);
        r.Intersect(new Rectangle(0, 0, Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height)));
        if (r.Width <= 0 || r.Height <= 0) r = new Rectangle(0, 0, ClientSize.Width, ClientSize.Height);
        return r;
    }

    private static Rectangle NormalizeRect(Point a, Point b)
    {
        int x = Math.Min(a.X, b.X);
        int y = Math.Min(a.Y, b.Y);
        int w = Math.Abs(a.X - b.X);
        int h = Math.Abs(a.Y - b.Y);
        return new Rectangle(x, y, w, h);
    }

    private static Color EnsureOpaque(Color c)
    {
        if (c.A == 255) return c;
        // WinForms controls do not support transparent BackColor; force opaque.
        return Color.FromArgb(255, c.R, c.G, c.B);
    }

    private static int ColorLuma(Color c) => (c.R * 30 + c.G * 59 + c.B * 11) / 100;

    private Color GetTextInputBackColor(Point location)
    {
        try
        {
            int sampleSize = 24;
            int x0 = Math.Max(0, location.X - sampleSize / 2);
            int y0 = Math.Max(0, location.Y - sampleSize / 2);
            int x1 = Math.Min(_screenshot.Width, x0 + sampleSize);
            int y1 = Math.Min(_screenshot.Height, y0 + sampleSize);
            if (x1 <= x0 || y1 <= y0) return Color.FromArgb(24, 24, 24);

            long sum = 0;
            int count = 0;
            for (int y = y0; y < y1; y += 2)
            {
                for (int x = x0; x < x1; x += 2)
                {
                    Color p = _screenshot.GetPixel(x, y);
                    sum += (p.R * 30 + p.G * 59 + p.B * 11) / 100;
                    count++;
                }
            }
            if (count == 0) return Color.FromArgb(24, 24, 24);
            int avg = (int)(sum / count);
            return avg > 140 ? Color.FromArgb(24, 24, 24) : Color.FromArgb(248, 248, 248);
        }
        catch
        {
            return Color.FromArgb(24, 24, 24);
        }
    }

    private Point ClientToScreenPoint(Point local)
    {
        // In PerMonitorV2 physical mode, client coords match the bitmap/virtual-screen coords.
        return new Point(local.X + _virtualBounds.Left, local.Y + _virtualBounds.Top);
    }

    private Rectangle VirtualToLocal(Rectangle r)
    {
        return new Rectangle(r.X - _virtualBounds.Left, r.Y - _virtualBounds.Top, r.Width, r.Height);
    }

    private Rectangle GetMonitorRectLocal(Point localPoint)
    {
        try
        {
            Point screenPoint = ClientToScreenPoint(localPoint);
            var screen = Screen.FromPoint(screenPoint);
            Rectangle local = VirtualToLocal(screen.Bounds);
            local.Intersect(new Rectangle(0, 0, _screenshot.Width, _screenshot.Height));
            if (local.Width > 0 && local.Height > 0)
                return local;
        }
        catch
        {
            // Fall back to the full virtual screen.
        }

        return new Rectangle(0, 0, _screenshot.Width, _screenshot.Height);
    }

    private Rectangle GetWindowRectAtScreenPoint(Point screenPoint)
    {
        Rectangle found = Rectangle.Empty;

        // EnumWindows returns top-level windows in Z-order (topmost first).
        // This avoids the unreliability of WS_EX_TRANSPARENT + WindowFromPoint on a TopMost overlay.
        // Important: do NOT filter by WS_POPUP/captionless styles here. Borderless fullscreen
        // windows (games, fullscreen video players, borderless browser fullscreen) are often
        // WS_POPUP and must still be selectable in window mode.
        EnumWindows((hwnd, _) =>
        {
            if (hwnd == Handle) return true;
            if (!IsWindowVisible(hwnd)) return true;
            if (IsIconic(hwnd)) return true;
            if (IsToolWindow(hwnd)) return true;
            if (IsCloaked(hwnd)) return true;

            if (!TryGetWindowBounds(hwnd, out Rectangle bounds)) return true;
            bounds.Intersect(_virtualBounds);
            if (bounds.Width <= 0 || bounds.Height <= 0) return true;

            if (bounds.Contains(screenPoint))
            {
                found = bounds;
                return false; // stop at the topmost matching window
            }

            return true;
        }, IntPtr.Zero);

        return found;
    }

    private static bool IsToolWindow(IntPtr hwnd)
    {
        int exStyle = GetWindowLongSafe(hwnd, GWL_EXSTYLE);
        return (exStyle & WS_EX_TOOLWINDOW) != 0;
    }

    private static bool IsCloaked(IntPtr hwnd)
    {
        int hr = DwmGetWindowAttributeInt(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int));
        return hr == 0 && cloaked != 0;
    }

    private static bool TryGetWindowBounds(IntPtr hwnd, out Rectangle bounds)
    {
        // Prefer DWMWA_EXTENDED_FRAME_BOUNDS to get the visible bounds (excludes DWM drop shadows).
        int hr = DwmGetWindowAttributeRect(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT rect, Marshal.SizeOf<RECT>());
        if (hr != 0)
        {
            if (!GetWindowRect(hwnd, out rect))
            {
                bounds = Rectangle.Empty;
                return false;
            }
        }

        bounds = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        return bounds.Width > 0 && bounds.Height > 0;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        try { _uiAnimTimer?.Stop(); _uiAnimTimer?.Dispose(); } catch { }
        _uiAnimTimer = null;
        try { _caretTimer?.Stop(); _caretTimer?.Dispose(); } catch { }
        _caretTimer = null;
        try
        {
            if (_textInput != null)
            {
                if (Controls.Contains(_textInput)) Controls.Remove(_textInput);
                _textInput.Dispose();
                _textInput = null;
            }
        }
        catch { }
        _annotations.Clear();
        _currentAnnotation = null;
        _freeformPoints.Clear();
        try { var bmp = _screenshot; _screenshot = null!; bmp?.Dispose(); } catch { }
        try { var bmp = _darkened; _darkened = null!; bmp?.Dispose(); } catch { }
    }

    // Win32 interop
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const int DWMWA_CLOAKED = 14;
    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;
    private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int SW_SHOW = 5;
    private const uint ASFW_ANY = 0xFFFFFFFF;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint dwProcessId);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SetActiveWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int DwmGetWindowAttributeRect(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int DwmGetWindowAttributeInt(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    private static int GetWindowLongSafe(IntPtr hWnd, int nIndex)
    {
        if (IntPtr.Size == 8) return (int)GetWindowLongPtr64(hWnd, nIndex);
        return GetWindowLong32(hWnd, nIndex);
    }
}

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

























































































