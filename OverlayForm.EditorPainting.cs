// CrispShot - fast Windows screenshot tool
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.IO;

namespace CrispShot;

public sealed partial class OverlayForm
{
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
        cx = DrawActionButton(g, cx, y, btn, "💾", "Speichern (Strg+S)", () => _ = SaveToFileAsync(), _ui.ActionSaveBg);
        cx += pad;
        cx = DrawActionButton(g, cx, y, btn, "OCR", "Text kopieren (OCR)", () => _ = RunOcrAsync(), _ocrBusy ? _ui.ActionOcrBusyBg : _ui.ActionOcrBg);
        cx += pad;
        cx = DrawActionButton(g, cx, y, btn, "📋", "Kopieren (Enter / Strg+C)", () => _ = ConfirmSelectionAsync(), _ui.ActionCopyBg);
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
}

