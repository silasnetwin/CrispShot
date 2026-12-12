using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.IO;

namespace CrispShot;

public sealed partial class OverlayForm
{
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
}
