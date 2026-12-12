using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.IO;

namespace CrispShot;

public sealed partial class OverlayForm
{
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
