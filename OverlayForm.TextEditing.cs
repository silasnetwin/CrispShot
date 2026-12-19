// CrispShot - fast Windows screenshot tool
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.IO;

namespace CrispShot;

public sealed partial class OverlayForm
{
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
    /// <summary>
    /// Disposes the inline text editor. WinForms controls do not own an
    /// explicitly assigned <see cref="Control.Font"/>, so it is released here.
    /// </summary>
    private void DestroyTextInput(TextBox? input)
    {
        if (input == null) return;
        if (Controls.Contains(input)) Controls.Remove(input);
        Font? font = null;
        try { font = input.Font; } catch { }
        input.Dispose();
        font?.Dispose();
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
        DestroyTextInput(input);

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
        DestroyTextInput(input);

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
}

