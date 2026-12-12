using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.IO;

namespace CrispShot;

public sealed partial class OverlayForm
{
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
}
