// CrispShot - fast Windows screenshot tool
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.IO;

namespace CrispShot;

public enum ClipMode { Rectangular, Freeform, Window, Fullscreen }

public sealed partial class OverlayForm : Form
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
    private bool _copyBusy;
    private bool _saveBusy;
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
            if (keyData == (Keys.Control | Keys.S)) { _ = SaveToFileAsync(); return true; }
            if (keyData == (Keys.Control | Keys.C)) { _ = ConfirmSelectionAsync(); return true; }
            if (keyData == Keys.Enter) { _ = ConfirmSelectionAsync(); return true; }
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
}

