using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace CrispShot;

public sealed class HotkeySettingsForm : Form
{
    // Layout (designed at 96 DPI; scaled automatically by AutoScaleMode.Dpi)
    private const int MarginLeft = 24;
    private const int CardTop = 92;
    private const int CardWidth = 472;
    private const int CardHeight = 496;
    private const int CardPad = 20;
    private const int RowControlX = 116;

    private readonly InputField _hotkeyField;
    private readonly TextBox _hotkeyInput;
    private readonly Label _status;
    private readonly RoundButton _save;
    private readonly RoundButton _cancel;
    private readonly InputField _folderField;
    private readonly TextBox _folderInput;
    private readonly RoundButton _browse;
    private readonly RoundButton _openFolder;
    private readonly CheckBox _showEditor;
    private readonly CheckBox _autoStart;
    private readonly CheckBox _autoUpdate;
    private readonly SegmentedControl _themeSeg;
    private readonly RoundedPanel _card;

    private readonly Label _title;
    private readonly Label _subtitle;
    private readonly List<Label> _sectionLabels = new();
    private readonly List<Label> _rowLabels = new();
    private readonly List<Label> _hintLabels = new();
    private readonly List<Label> _toggleLabels = new();
    private readonly List<Control> _cardChildren = new();
    private readonly List<ToggleSwitch> _toggles = new();

    private ThemeMode _selectedTheme;
    private HotkeySetting _pendingHotkey;

    // Current palette
    private bool _light;
    private Color _formBg, _cardBg, _cardBorder, _fg, _fg2, _fg3;
    private Color _inputBg, _inputFg, _inputBorder, _accent, _sep;
    private Color _btnBg, _btnFg, _btnBorder, _btnHover;
    private Color _switchOff, _switchThumb;

    public AppSettings UpdatedSettings { get; private set; }

    public HotkeySettingsForm(AppSettings current)
    {
        _pendingHotkey = current.Hotkey.Clone();
        _selectedTheme = current.ThemeMode;
        UpdatedSettings = new AppSettings
        {
            Hotkey = current.Hotkey.Clone(),
            SaveFolder = current.SaveFolder,
            AutoStart = current.AutoStart,
            QuickCopyMode = current.QuickCopyMode,
            ThemeMode = current.ThemeMode,
            AutoUpdate = current.AutoUpdate
        };

        Text = "CrispShot - Einstellungen";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(520, 668);
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        KeyPreview = true;
        DoubleBuffered = true;

        TrySetAppIcon();

        _title = new Label
        {
            Text = "Einstellungen",
            Font = new Font("Segoe UI Semibold", 18f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(MarginLeft, 18)
        };

        _subtitle = new Label
        {
            Text = "CrispShot läuft im Hintergrund. Hotkey drücken, Bereich wählen, fertig.",
            Font = new Font("Segoe UI", 9f),
            AutoSize = false,
            Size = new Size(470, 20),
            Location = new Point(MarginLeft + 2, 54)
        };

        _card = new RoundedPanel
        {
            Location = new Point(MarginLeft, CardTop),
            Size = new Size(CardWidth, CardHeight),
            Radius = 12
        };
        _card.Separators.AddRange([106, 218, 388]);

        // --- Aufnahme ---
        AddSection("AUFNAHME", 12);

        _rowLabels.Add(AddCardLabel("Hotkey:", new Point(CardPad, 45), isRowLabel: true));

        _hotkeyInput = new TextBox
        {
            ReadOnly = true,
            Text = _pendingHotkey.DisplayString(),
            Font = new Font("Segoe UI", 10f)
        };
        _hotkeyField = new InputField(_hotkeyInput)
        {
            Location = new Point(RowControlX, 38),
            Size = new Size(CardWidth - RowControlX - CardPad, 32)
        };
        AddCardControl(_hotkeyField);

        _status = AddCardLabel($"Aktuell: {_pendingHotkey.DisplayString()} – klick ins Feld zum Ändern.", new Point(RowControlX, 76), isHint: true, size: new Size(340, 16));

        // --- Speichern ---
        AddSection("SPEICHERN", 118);

        _rowLabels.Add(AddCardLabel("Speicherordner:", new Point(CardPad, 147), isRowLabel: true));

        _folderInput = new TextBox
        {
            Text = current.ResolveSaveFolder(),
            Font = new Font("Segoe UI", 9.5f)
        };
        _folderField = new InputField(_folderInput)
        {
            Location = new Point(RowControlX, 140),
            Size = new Size(248, 32)
        };
        AddCardControl(_folderField);

        _browse = MakeButton("Durchsuchen", new Point(RowControlX + 256, 140), new Size(84, 32));
        _browse.Click += (_, _) => BrowseFolder();
        AddCardControl(_browse);

        _openFolder = MakeButton("Im Explorer öffnen", new Point(RowControlX, 182), new Size(140, 28));
        _openFolder.Click += (_, _) => OpenFolderFromInput();
        AddCardControl(_openFolder);

        // --- Verhalten ---
        AddSection("VERHALTEN", 230);

        _showEditor = AddToggle("Editor-Leiste nach Auswahl anzeigen", 252);
        _showEditor.Checked = !current.QuickCopyMode;
        _hintLabels.Add(AddCardLabel("Aus: Auswahl wird sofort in die Zwischenablage kopiert (Schnell-Modus).", new Point(CardPad, 286), isHint: true, size: new Size(430, 16)));

        _autoStart = AddToggle("Mit Windows starten (Autostart)", 308);
        _autoStart.Checked = current.AutoStart;

        _autoUpdate = AddToggle("Automatisch nach Updates suchen", 348);
        _autoUpdate.Checked = current.AutoUpdate;

        // --- Darstellung ---
        AddSection("DARSTELLUNG", 400);

        _rowLabels.Add(AddCardLabel("Darstellung:", new Point(CardPad, 433), isRowLabel: true));

        _themeSeg = new SegmentedControl
        {
            Location = new Point(RowControlX, 426),
            Size = new Size(260, 30),
            Items = ["System", "Hell", "Dunkel"]
        };
        _themeSeg.SelectedIndex = _selectedTheme switch
        {
            ThemeMode.Light => 1,
            ThemeMode.Dark => 2,
            _ => 0
        };
        _themeSeg.SelectedIndexChanged += (_, _) =>
        {
            _selectedTheme = _themeSeg.SelectedIndex switch
            {
                1 => ThemeMode.Light,
                2 => ThemeMode.Dark,
                _ => ThemeMode.System
            };
            ApplyTheme(_selectedTheme);
        };
        AddCardControl(_themeSeg);

        _hintLabels.Add(AddCardLabel("\"System\" folgt automatisch der Windows-Einstellung.", new Point(RowControlX, 462), isHint: true, size: new Size(340, 16)));

        // --- Buttons ---
        _cancel = new RoundButton
        {
            Text = "Abbrechen",
            Location = new Point(306, 612),
            Size = new Size(88, 36),
            DialogResult = DialogResult.Cancel
        };
        _cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        _save = new RoundButton
        {
            Text = "Speichern",
            Location = new Point(402, 612),
            Size = new Size(94, 36)
        };
        _save.Click += (_, _) => SaveAndClose();

        Controls.AddRange([_title, _subtitle, _card, _cancel, _save]);
        AcceptButton = _save;
        CancelButton = _cancel;

        ApplyTheme(current.ThemeMode);
    }

    private void TrySetAppIcon()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            Icon? icon = null;
            if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe) &&
                Path.GetFileName(exe).Equals("CrispShot.exe", StringComparison.OrdinalIgnoreCase))
            {
                icon = Icon.ExtractAssociatedIcon(exe);
            }
            Icon = icon ?? AppIconFactory.Create();
        }
        catch
        {
            try { Icon = AppIconFactory.Create(); } catch { }
        }
    }

    // ------------------------------------------------------------- theming

    private void ApplyTheme(ThemeMode mode)
    {
        _light = ThemeResolver.Resolve(mode) == EffectiveTheme.Light;

        if (_light)
        {
            _formBg = Color.FromArgb(242, 242, 247);
            _cardBg = Color.White;
            _cardBorder = Color.FromArgb(229, 229, 234);
            _fg = Color.FromArgb(29, 29, 31);
            _fg2 = Color.FromArgb(110, 110, 115);
            _fg3 = Color.FromArgb(60, 60, 67);
            _inputBg = Color.FromArgb(242, 242, 247);
            _inputFg = Color.FromArgb(29, 29, 31);
            _inputBorder = Color.FromArgb(209, 209, 214);
            _accent = Color.FromArgb(0, 122, 255);
            _sep = Color.FromArgb(229, 229, 234);
            _btnBg = Color.White;
            _btnFg = Color.FromArgb(29, 29, 31);
            _btnBorder = Color.FromArgb(209, 209, 214);
            _btnHover = Color.FromArgb(242, 242, 247);
            _switchOff = Color.FromArgb(174, 174, 178);
            _switchThumb = Color.White;
        }
        else
        {
            _formBg = Color.FromArgb(28, 28, 30);
            _cardBg = Color.FromArgb(44, 44, 46);
            _cardBorder = Color.FromArgb(58, 58, 60);
            _fg = Color.FromArgb(242, 242, 247);
            _fg2 = Color.FromArgb(142, 142, 147);
            _fg3 = Color.FromArgb(209, 209, 214);
            _inputBg = Color.FromArgb(58, 58, 60);
            _inputFg = Color.FromArgb(242, 242, 247);
            _inputBorder = Color.FromArgb(72, 72, 74);
            _accent = Color.FromArgb(10, 132, 255);
            _sep = Color.FromArgb(58, 58, 60);
            _btnBg = Color.FromArgb(58, 58, 60);
            _btnFg = Color.FromArgb(242, 242, 247);
            _btnBorder = Color.FromArgb(72, 72, 74);
            _btnHover = Color.FromArgb(72, 72, 74);
            _switchOff = Color.FromArgb(99, 99, 102);
            _switchThumb = Color.White;
        }

        BackColor = _formBg;
        ForeColor = _fg;

        _title.ForeColor = _fg;
        _subtitle.ForeColor = _fg2;

        _card.FillColor = _cardBg;
        _card.BorderColor = _cardBorder;
        _card.SeparatorColor = _sep;
        _card.Invalidate();

        foreach (var c in _cardChildren)
            c.BackColor = _cardBg;

        foreach (var l in _sectionLabels) l.ForeColor = _fg2;
        foreach (var l in _rowLabels) l.ForeColor = _fg3;
        foreach (var l in _hintLabels) l.ForeColor = _fg2;
        foreach (var l in _toggleLabels) l.ForeColor = _fg;

        _hotkeyField.FillColor = _inputBg;
        _hotkeyField.BorderColor = _inputBorder;
        _hotkeyField.FocusColor = _accent;
        _hotkeyField.Invalidate();
        _hotkeyInput.BackColor = _inputBg;
        _hotkeyInput.ForeColor = _inputFg;

        _folderField.FillColor = _inputBg;
        _folderField.BorderColor = _inputBorder;
        _folderField.FocusColor = _accent;
        _folderField.Invalidate();
        _folderInput.BackColor = _inputBg;
        _folderInput.ForeColor = _inputFg;

        foreach (var t in _toggles)
        {
            t.OnColor = _accent;
            t.OffColor = _switchOff;
            t.ThumbColor = _switchThumb;
            t.Invalidate();
        }

        _themeSeg.TrackColor = _inputBg;
        _themeSeg.SelectedColor = _accent;
        _themeSeg.TextColor = _fg;
        _themeSeg.SelectedTextColor = Color.White;
        _themeSeg.Invalidate();

        StyleSecondary(_browse);
        StyleSecondary(_openFolder);
        StyleSecondary(_cancel);

        _save.FillColor = _accent;
        _save.HoverColor = ControlPaint.Light(_accent, 0.12f);
        _save.BorderColor = Color.Empty;
        _save.TextColor = Color.White;
        _save.Invalidate();

        // Keep semantic status color when set (valid/invalid hotkey), otherwise muted.
        if (_status.ForeColor != Color.DarkGreen && _status.ForeColor != Color.DarkOrange &&
            _status.ForeColor != Color.SeaGreen && _status.ForeColor != Color.Orange &&
            _status.ForeColor != Color.FromArgb(48, 209, 88))
        {
            _status.ForeColor = _fg2;
        }

        UpdateTitleBarTheme();
    }

    private void StyleSecondary(RoundButton b)
    {
        b.FillColor = _btnBg;
        b.HoverColor = _btnHover;
        b.BorderColor = _btnBorder;
        b.TextColor = _btnFg;
        b.Invalidate();
    }

    // -------------------------------------------------------------- titlebar

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateTitleBarTheme();
    }

    private void UpdateTitleBarTheme()
    {
        if (!IsHandleCreated) return;
        try
        {
            int dark = _light ? 0 : 1;
            if (DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int)) != 0)
                DwmSetWindowAttribute(Handle, 19, ref dark, sizeof(int));
        }
        catch { }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        // Soft shadow behind the main card.
        var r = new Rectangle(_card.Left, _card.Top + 2, _card.Width, _card.Height);
        for (int i = 4; i >= 1; i--)
        {
            int alpha = _light ? 6 : 14;
            using var b = new SolidBrush(Color.FromArgb(alpha, 0, 0, 0));
            e.Graphics.FillRoundedRectangleCompat(b, Rectangle.Inflate(r, i, i), 12 + i);
        }
    }

    // ------------------------------------------------------------- builders

    private void AddSection(string text, int y)
    {
        var label = new Label
        {
            Text = text,
            AutoSize = true,
            Location = new Point(CardPad, y),
            Font = new Font("Segoe UI", 8.25f, FontStyle.Bold)
        };
        _sectionLabels.Add(label);
        AddCardControl(label);
    }

    private Label AddCardLabel(string text, Point location, bool isRowLabel = false, bool isHint = false, Size? size = null)
    {
        var label = new Label
        {
            Text = text,
            AutoSize = size == null,
            Location = location,
            Font = isHint ? new Font("Segoe UI", 8.5f) : Font
        };
        if (size != null) label.Size = size.Value;
        if (isRowLabel) _rowLabels.Add(label);
        else if (isHint) _hintLabels.Add(label);
        AddCardControl(label);
        return label;
    }

    private ToggleSwitch AddToggle(string text, int rowTop)
    {
        var label = new Label
        {
            Text = text,
            AutoSize = true,
            Location = new Point(CardPad, rowTop + 7)
        };
        _toggleLabels.Add(label);
        AddCardControl(label);

        var toggle = new ToggleSwitch
        {
            Location = new Point(CardWidth - CardPad - 44, rowTop + 4),
            Size = new Size(44, 24)
        };
        _toggles.Add(toggle);
        AddCardControl(toggle);

        label.Cursor = Cursors.Hand;
        label.Click += (_, _) => toggle.Checked = !toggle.Checked;
        return toggle;
    }

    private void AddCardControl(Control c)
    {
        _cardChildren.Add(c);
        _card.Controls.Add(c);
    }

    private RoundButton MakeButton(string text, Point location, Size size)
    {
        return new RoundButton
        {
            Text = text,
            Location = location,
            Size = size
        };
    }

    // ------------------------------------------------------------- actions

    private void BrowseFolder()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Screenshot-Ordner auswählen",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(_folderInput.Text) ? _folderInput.Text : AppSettings.DefaultSaveFolder(),
            ShowNewFolderButton = true
        };
        if (dlg.ShowDialog(this) == DialogResult.OK)
            _folderInput.Text = dlg.SelectedPath;
    }

    private void OpenFolderFromInput()
    {
        try
        {
            string folder = string.IsNullOrWhiteSpace(_folderInput.Text)
                ? AppSettings.DefaultSaveFolder()
                : Environment.ExpandEnvironmentVariables(_folderInput.Text.Trim());
            Directory.CreateDirectory(folder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = folder,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Ordner konnte nicht geöffnet werden:\n" + ex.Message,
                "CrispShot", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SaveAndClose()
    {
        if (!_pendingHotkey.IsValid)
        {
            MessageBox.Show(this,
                "Bitte eine gültige Tastenkombination wählen (mindestens ein Modifier wie Ctrl/Alt/Shift/Win und eine Taste).",
                "Ungültiger Hotkey", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string folder = _folderInput.Text.Trim();
        if (string.IsNullOrWhiteSpace(folder))
            folder = AppSettings.DefaultSaveFolder();

        UpdatedSettings = new AppSettings
        {
            Hotkey = _pendingHotkey.Clone(),
            SaveFolder = folder,
            AutoStart = _autoStart.Checked,
            QuickCopyMode = !_showEditor.Checked,
            ThemeMode = _selectedTheme,
            AutoUpdate = _autoUpdate.Checked
        };

        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        // Only capture hotkeys when the hotkey input is focused (avoids breaking folder text input).
        if (!_hotkeyInput.Focused)
        {
            base.OnKeyDown(e);
            return;
        }

        var key = e.KeyCode == Keys.None ? e.KeyData & Keys.KeyCode : e.KeyCode;
        bool win = (GetAsyncKeyState((int)Keys.LWin) & 0x8000) != 0 || (GetAsyncKeyState((int)Keys.RWin) & 0x8000) != 0;

        // Plain Escape cancels dialog; Escape with modifiers can be chosen as hotkey.
        if (key == Keys.Escape && !e.Control && !e.Alt && !e.Shift && !win)
        {
            base.OnKeyDown(e);
            DialogResult = DialogResult.Cancel;
            Close();
            return;
        }

        base.OnKeyDown(e);
        e.SuppressKeyPress = true;
        e.Handled = true;

        // Ignore pure modifier presses
        if (HotkeySetting.IsModifierKey(key))
        {
            var preview = new HotkeySetting { Ctrl = e.Control, Alt = e.Alt, Shift = e.Shift, Win = win, Key = Keys.None };
            _hotkeyInput.Text = (preview.Ctrl || preview.Alt || preview.Shift || preview.Win)
                ? string.Join(" + ", new[] { preview.Ctrl ? "Ctrl" : null, preview.Alt ? "Alt" : null, preview.Shift ? "Shift" : null, preview.Win ? "Win" : null }.Where(x => x != null)) + " + ..."
                : "Tastenkombination drücken...";
            return;
        }

        var next = new HotkeySetting { Ctrl = e.Control, Alt = e.Alt, Shift = e.Shift, Win = win, Key = key };
        _pendingHotkey = next;
        _hotkeyInput.Text = next.DisplayString();
        _status.Text = next.IsValid ? "Bereit zum Speichern." : "Bitte mindestens einen Modifier wählen (Ctrl/Alt/Shift/Win).";
        _status.ForeColor = next.IsValid
            ? (_light ? Color.ForestGreen : Color.FromArgb(48, 209, 88))
            : Color.Orange;
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    // ------------------------------------------------------------- controls

    private sealed class RoundedPanel : Panel
    {
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color FillColor { get; set; } = Color.Empty;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color BorderColor { get; set; } = Color.Empty;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color SeparatorColor { get; set; } = Color.Empty;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int Radius { get; set; } = 12;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public List<int> Separators { get; } = new();

        public RoundedPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);

            if (FillColor != Color.Empty)
            {
                using var b = new SolidBrush(FillColor);
                g.FillRoundedRectangleCompat(b, r, Radius);
            }
            if (BorderColor != Color.Empty)
            {
                using var p = new Pen(BorderColor);
                g.DrawRoundedRectangleCompat(p, r, Radius);
            }
            if (SeparatorColor != Color.Empty)
            {
                using var p = new Pen(SeparatorColor);
                foreach (int y in Separators)
                    g.DrawLine(p, 20, y, Width - 20, y);
            }

            base.OnPaint(e);
        }
    }

    private sealed class InputField : Panel
    {
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color FillColor { get; set; } = Color.Empty;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color BorderColor { get; set; } = Color.Empty;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color FocusColor { get; set; } = Color.Empty;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int Radius { get; set; } = 8;

        public TextBox Inner { get; }

        public InputField(TextBox inner)
        {
            Inner = inner;
            DoubleBuffered = true;
            ResizeRedraw = true;

            inner.BorderStyle = BorderStyle.None;
            Controls.Add(inner);

            inner.GotFocus += (_, _) => Invalidate();
            inner.LostFocus += (_, _) => Invalidate();

            Resize += (_, _) => LayoutInner();
            LayoutInner();
        }

        private void LayoutInner()
        {
            Inner.Location = new Point(10, Math.Max(0, (Height - Inner.Height) / 2));
            Inner.Width = Math.Max(10, Width - 20);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);

            if (FillColor != Color.Empty)
            {
                using var b = new SolidBrush(FillColor);
                g.FillRoundedRectangleCompat(b, r, Radius);
            }

            Color border = Inner.Focused && FocusColor != Color.Empty ? FocusColor : BorderColor;
            if (border != Color.Empty)
            {
                using var p = new Pen(border, Inner.Focused ? 1.6f : 1f);
                g.DrawRoundedRectangleCompat(p, r, Radius);
            }

            base.OnPaint(e);
        }
    }

    private sealed class RoundButton : Button
    {
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color FillColor { get; set; } = Color.Empty;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color HoverColor { get; set; } = Color.Empty;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color BorderColor { get; set; } = Color.Empty;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color TextColor { get; set; } = Color.White;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int Radius { get; set; } = 8;

        private bool _hover;

        public RoundButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);

            Color fill = _hover && HoverColor != Color.Empty ? HoverColor : FillColor;
            if (fill != Color.Empty)
            {
                using var b = new SolidBrush(fill);
                g.FillRoundedRectangleCompat(b, r, Radius);
            }
            if (BorderColor != Color.Empty)
            {
                using var p = new Pen(BorderColor);
                g.DrawRoundedRectangleCompat(p, r, Radius);
            }

            TextRenderer.DrawText(g, Text, Font, r, TextColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    private sealed class ToggleSwitch : CheckBox
    {
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color OnColor { get; set; } = Color.FromArgb(10, 132, 255);
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color OffColor { get; set; } = Color.FromArgb(99, 99, 102);
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color ThumbColor { get; set; } = Color.White;

        public ToggleSwitch()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            TabStop = false;
        }

        protected override void OnCheckedChanged(EventArgs e)
        {
            base.OnCheckedChanged(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int trackH = Math.Min(24, Height);
            int trackW = Math.Min(42, Width);
            var track = new Rectangle((Width - trackW) / 2, (Height - trackH) / 2, trackW, trackH);

            using (var path = RoundedPath(track, trackH / 2))
            using (var b = new SolidBrush(Checked ? OnColor : OffColor))
                g.FillPath(b, path);

            int d = trackH - 4;
            int tx = Checked ? track.Right - d - 2 : track.Left + 2;
            using var thumb = new SolidBrush(ThumbColor);
            g.FillEllipse(thumb, tx, track.Top + 2, d, d);
        }

        private static GraphicsPath RoundedPath(Rectangle r, int radius)
        {
            int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    private sealed class SegmentedControl : Control
    {
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string[] Items { get; set; } = [];
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int SelectedIndex { get; set; }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color TrackColor { get; set; } = Color.FromArgb(58, 58, 60);
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color SelectedColor { get; set; } = Color.FromArgb(10, 132, 255);
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color TextColor { get; set; } = Color.White;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color SelectedTextColor { get; set; } = Color.White;

        public event EventHandler? SelectedIndexChanged;

        public SegmentedControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            TabStop = false;
            Font = new Font("Segoe UI", 9f);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            using (var b = new SolidBrush(TrackColor))
                g.FillRoundedRectangleCompat(b, new Rectangle(0, 0, Width - 1, Height - 1), Height / 2);

            if (Items.Length == 0) return;
            int segW = (Width - 4) / Items.Length;
            var pill = new Rectangle(2 + SelectedIndex * segW, 2, segW, Height - 4);
            using (var b = new SolidBrush(SelectedColor))
                g.FillRoundedRectangleCompat(b, pill, pill.Height / 2);

            for (int i = 0; i < Items.Length; i++)
            {
                var r = new Rectangle(2 + i * segW, 2, segW, Height - 4);
                TextRenderer.DrawText(g, Items[i], Font, r,
                    i == SelectedIndex ? SelectedTextColor : TextColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (Items.Length == 0) return;
            int segW = (Width - 4) / Items.Length;
            int index = Math.Clamp((e.X - 2) / Math.Max(1, segW), 0, Items.Length - 1);
            if (index == SelectedIndex) return;
            SelectedIndex = index;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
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
