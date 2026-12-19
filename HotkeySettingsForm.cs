// CrispShot - fast Windows screenshot tool
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace CrispShot;

public enum SettingsRequest
{
    None,
    CheckUpdates,
    Uninstall
}

public sealed class HotkeySettingsForm : Form
{
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;
    private const int WM_NCLBUTTONDOWN = 0xA1;
    private const int HTCAPTION = 0x2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private readonly AppSettings _current;
    private readonly RoundedField _hotkeyField;
    private readonly ThemedButton _hotkeyResetBtn;
    private readonly RoundedField _folderField;
    private readonly ThemedButton _browseBtn;
    private readonly ThemedButton _openFolderBtn;
    private readonly ToggleSwitch _editorToggle;
    private readonly ToggleSwitch _autostartToggle;
    private readonly ToggleSwitch _autoUpdateToggle;
    private readonly SegmentedControl _themeSegments;
    private readonly Label _status;
    private readonly ThemedButton _saveBtn;
    private readonly ThemedButton _cancelBtn;
    private readonly LinkLabel _updateLink;
    private readonly LinkLabel _uninstallLink;
    private readonly LinkLabel _uploadLink;

    private readonly Panel _header;
    private readonly Panel _closeBtn;
    private bool _closeHover;

    private SettingsPalette _palette = SettingsPalette.Dark;
    private HotkeySetting _pendingHotkey;
    private UploadSettings _pendingUpload;

    public AppSettings UpdatedSettings { get; private set; }
    public SettingsRequest RequestedAction { get; private set; } = SettingsRequest.None;

    public HotkeySettingsForm(AppSettings current)
    {
        _current = current;
        _pendingHotkey = current.Hotkey.Clone();
        _pendingUpload = (current.Upload ?? new UploadSettings()).Clone();
        UpdatedSettings = new AppSettings
        {
            Hotkey = current.Hotkey.Clone(),
            SaveFolder = current.SaveFolder,
            AutoStart = current.AutoStart,
            QuickCopyMode = current.QuickCopyMode,
            ThemeMode = current.ThemeMode,
            AutoUpdate = current.AutoUpdate,
            Upload = _pendingUpload.Clone(),
            TrustedPlugins = new Dictionary<string, string>(current.TrustedPlugins, StringComparer.OrdinalIgnoreCase)
        };
        _palette = SettingsPalette.For(ThemeResolver.Resolve(current.ThemeMode));

        Text = "CrispShot Einstellungen";
        FormBorderStyle = FormBorderStyle.None;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(600, 600);
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
        KeyPreview = true;
        DoubleBuffered = true;
        Padding = new Padding(1);

        // ---- Header -------------------------------------------------------
        _header = new BufferedPanel { Dock = DockStyle.Top, Height = 52 };
        _header.Paint += Header_Paint;
        _header.MouseDown += Header_MouseDown;

        var title = new Label
        {
            Text = "CrispShot",
            Font = new Font("Segoe UI Semibold", 12.5f, FontStyle.Bold, GraphicsUnit.Point),
            AutoSize = true,
            Location = new Point(18, 14),
            BackColor = Color.Transparent
        };
        title.MouseDown += Header_MouseDown;

        var subtitle = new Label
        {
            Text = "Einstellungen",
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point),
            AutoSize = true,
            Location = new Point(104, 17),
            BackColor = Color.Transparent
        };
        subtitle.MouseDown += Header_MouseDown;

        _closeBtn = new Panel
        {
            Size = new Size(40, 32),
            Location = new Point(ClientSize.Width - 46, 10),
            BackColor = Color.Transparent
        };
        _closeBtn.Paint += CloseBtn_Paint;
        _closeBtn.MouseEnter += (_, _) => { _closeHover = true; _closeBtn.Invalidate(); };
        _closeBtn.MouseLeave += (_, _) => { _closeHover = false; _closeBtn.Invalidate(); };
        _closeBtn.Click += (_, _) => CancelAndClose();

        _header.Controls.Add(title);
        _header.Controls.Add(subtitle);
        _header.Controls.Add(_closeBtn);

        void LayoutClose() => _closeBtn.Location = new Point(_header.Width - _closeBtn.Width - 8, 10);
        _header.Resize += (_, _) => LayoutClose();
        LayoutClose();

        Panel MakeSeparator(int y) => new()
        {
            Location = new Point(24, y),
            Size = new Size(552, 1),
            Tag = "separator",
            BackColor = Color.Transparent
        };

        const int leftCol = 24;
        const int inputX = 160;
        const int rightEdge = 576;

        // ---- Aufnahme -----------------------------------------------------
        var captureSection = new SectionHeader("AUFNAHME") { Location = new Point(leftCol, 68), Width = 552 };

        var hotkeyLabel = MakeLabel("Globaler Hotkey", leftCol, 100);
        _hotkeyField = new RoundedField(_pendingHotkey.DisplayString(), readOnly: true)
        {
            Location = new Point(inputX, 94),
            Size = new Size(260, 32)
        };
        _hotkeyField.SuppressCaret = true;
        _hotkeyField.Box.KeyDown += HotkeyBox_KeyDown;

        _hotkeyResetBtn = new ThemedButton("Standard")
        {
            Location = new Point(468, 94),
            Size = new Size(108, 32),
            Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point)
        };
        _hotkeyResetBtn.Click += (_, _) =>
        {
            _pendingHotkey = HotkeySetting.Default();
            _hotkeyField.Box.Text = _pendingHotkey.DisplayString();
            SetStatus("Standard-Hotkey wiederhergestellt.", accent: true);
        };

        var hotkeyHint = MakeHint("Klicke das Feld an und drücke deine Kombination (z. B. Ctrl + Shift + S).", leftCol, 134);

        var sep1 = MakeSeparator(164);

        // ---- Speichern ----------------------------------------------------
        var folderSection = new SectionHeader("SPEICHERN") { Location = new Point(leftCol, 181), Width = 552 };

        var folderLabel = MakeLabel("Speicherordner", leftCol, 213);
        _folderField = new RoundedField(current.ResolveSaveFolder())
        {
            Location = new Point(inputX, 207),
            Size = new Size(264, 32)
        };

        _browseBtn = new ThemedButton("Durchsuchen")
        {
            Location = new Point(432, 207),
            Size = new Size(86, 32),
            Font = new Font("Segoe UI", 8.75f, FontStyle.Regular, GraphicsUnit.Point)
        };
        _browseBtn.Click += (_, _) => BrowseFolder();

        _openFolderBtn = new ThemedButton("Öffnen")
        {
            Location = new Point(526, 207),
            Size = new Size(50, 32),
            Font = new Font("Segoe UI", 8.75f, FontStyle.Regular, GraphicsUnit.Point)
        };
        _openFolderBtn.Click += (_, _) => OpenFolderFromInput();

        var sep2 = MakeSeparator(255);

        // ---- Verhalten ----------------------------------------------------
        var behaviorSection = new SectionHeader("VERHALTEN") { Location = new Point(leftCol, 272), Width = 552 };

        _editorToggle = new ToggleSwitch { Location = new Point(leftCol, 298) };
        _editorToggle.IsOn = !current.QuickCopyMode;
        var editorLabel = MakeLabel("Editor-Leiste nach Auswahl anzeigen", 74, 300);
        var editorHint = MakeHint("Deaktiviert kopiert die Auswahl ohne Editor direkt in die Zwischenablage.", 74, 319);
        editorHint.Font = new Font("Segoe UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point);

        _autostartToggle = new ToggleSwitch { Location = new Point(leftCol, 342) };
        _autostartToggle.IsOn = current.AutoStart;
        var autostartLabel = MakeLabel("Mit Windows starten (Autostart)", 74, 344);

        _autoUpdateToggle = new ToggleSwitch { Location = new Point(leftCol, 386) };
        _autoUpdateToggle.IsOn = current.AutoUpdate;
        var autoUpdateLabel = MakeLabel("Automatisch nach Updates suchen", 74, 388);

        var sep3 = MakeSeparator(422);

        // ---- Darstellung ---------------------------------------------------
        var appearanceSection = new SectionHeader("DARSTELLUNG") { Location = new Point(leftCol, 439), Width = 552 };

        var themeLabel = MakeLabel("Design", leftCol, 471);
        _themeSegments = new SegmentedControl(["Dunkel", "Hell", "System"])
        {
            Location = new Point(inputX, 465),
            Size = new Size(rightEdge - inputX, 30)
        };
        _themeSegments.SelectedIndex = ThemeModeToIndex(current.ThemeMode);
        _themeSegments.SelectionChanged += () =>
        {
            var next = SettingsPalette.For(ThemeResolver.Resolve(IndexToThemeMode(_themeSegments.SelectedIndex)));
            if (ReferenceEquals(next, _palette)) return;
            ApplyTheme(next);
        };

        // ---- Aktionen + Footer --------------------------------------------
        _status = new Label
        {
            Text = "",
            AutoSize = true,
            Location = new Point(260, 521),
            BackColor = Color.Transparent
        };

        _saveBtn = new ThemedButton("Speichern", ThemedButtonLook.Accent)
        {
            Location = new Point(leftCol, 513),
            Size = new Size(110, 34),
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold, GraphicsUnit.Point)
        };
        _saveBtn.Click += (_, _) => SaveSettings();

        _cancelBtn = new ThemedButton("Abbrechen")
        {
            Location = new Point(142, 514),
            Size = new Size(100, 32)
        };
        _cancelBtn.Click += (_, _) => CancelAndClose();

        var footerSeparator = new Panel
        {
            Location = new Point(0, 559),
            Size = new Size(ClientSize.Width, 1),
            Tag = "separator",
            BackColor = Color.Transparent
        };

        string versionText = "CrispShot v" + NormalizedVersion() + GetPluginStatusSuffix();
        var version = MakeLabel(versionText, leftCol, 571);
        version.Tag = "muted";
        version.Font = new Font("Segoe UI", 8.75f, FontStyle.Regular, GraphicsUnit.Point);

        _updateLink = MakeFooterLink("Nach Updates suchen");
        _uninstallLink = MakeFooterLink("Deinstallieren");
        _uploadLink = MakeFooterLink("Upload konfigurieren...");
        _updateLink.AutoSize = true;
        _uninstallLink.AutoSize = true;
        _uploadLink.AutoSize = true;
        // Position right-aligned in footer row.
        int uninstallWidth = TextRenderer.MeasureText("Deinstallieren", _uninstallLink.Font).Width;
        int updateWidth = TextRenderer.MeasureText("Nach Updates suchen", _updateLink.Font).Width;
        int uploadWidth = TextRenderer.MeasureText("Upload konfigurieren...", _uploadLink.Font).Width;
        _uninstallLink.Location = new Point(rightEdge - uninstallWidth, 570);
        _updateLink.Location = new Point(_uninstallLink.Left - updateWidth - 18, 570);
        _uploadLink.Location = new Point(_updateLink.Left - uploadWidth - 18, 570);
        _updateLink.Click += (_, _) =>
        {
            RequestedAction = SettingsRequest.CheckUpdates;
            DialogResult = DialogResult.Cancel;
            Close();
        };
        _uninstallLink.Click += (_, _) =>
        {
            RequestedAction = SettingsRequest.Uninstall;
            DialogResult = DialogResult.Cancel;
            Close();
        };
        _uploadLink.Click += (_, _) => OpenUploadSettings();

        AcceptButton = _saveBtn;
        CancelButton = _cancelBtn;

        Controls.AddRange([
            _header,
            captureSection, hotkeyLabel, _hotkeyField, _hotkeyResetBtn, hotkeyHint,
            sep1,
            folderSection, folderLabel, _folderField, _browseBtn, _openFolderBtn,
            sep2,
            behaviorSection, _editorToggle, editorLabel, editorHint,
            _autostartToggle, autostartLabel,
            _autoUpdateToggle, autoUpdateLabel,
            sep3,
            appearanceSection, themeLabel, _themeSegments,
            _status, _saveBtn, _cancelBtn, footerSeparator, version, _uploadLink, _updateLink, _uninstallLink
        ]);

        ApplyTheme(_palette);
    }

    private static string NormalizedVersion()
    {
        return UpdateManager.CurrentDisplayVersion();
    }

    private static string GetPluginStatusSuffix()
    {
        try
        {
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "CrispSuite", "active-plugins.json");
            if (!File.Exists(path))
                return string.Empty;

            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array)
                return string.Empty;

            int count = doc.RootElement.GetArrayLength();
            if (count <= 0) return string.Empty;
            return count == 1 ? " · 1 Plugin" : $" · {count} Plugins";
        }
        catch
        {
            return string.Empty;
        }
    }

    private Label MakeLabel(string text, int x, int y) => new()
    {
        Text = text,
        AutoSize = true,
        Location = new Point(x, y),
        BackColor = Color.Transparent
    };

    private Label MakeHint(string text, int x, int y) => new()
    {
        Text = text,
        AutoSize = true,
        Font = new Font("Segoe UI", 8.25f, FontStyle.Regular, GraphicsUnit.Point),
        Location = new Point(x, y),
        BackColor = Color.Transparent,
        Tag = "muted"
    };

    private static LinkLabel MakeFooterLink(string text) => new()
    {
        Text = text,
        AutoSize = true,
        BackColor = Color.Transparent,
        LinkBehavior = LinkBehavior.HoverUnderline,
        Font = new Font("Segoe UI", 8.75f, FontStyle.Regular, GraphicsUnit.Point),
        Margin = Padding.Empty,
        TabStop = true
    };

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x02000000; // WS_EX_COMPOSITED - flicker-free repaints
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            int pref = DWMWCP_ROUND;
            DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
        }
        catch { }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(_palette.Border);
        e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    private void Header_Paint(object? sender, PaintEventArgs e)
    {
        e.Graphics.Clear(_palette.Bg);
        using var pen = new Pen(_palette.Border);
        e.Graphics.DrawLine(pen, 0, _header.Height - 1, _header.Width, _header.Height - 1);
    }

    private void Header_MouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        ReleaseCapture();
        SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
    }

    private void CloseBtn_Paint(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = _closeBtn.ClientRectangle;
        bool light = SettingsPainting.IsLight(_palette.Bg);

        if (_closeHover)
        {
            using var bg = new SolidBrush(light ? Color.FromArgb(255, 232, 232) : Color.FromArgb(52, 40, 46));
            using var path = SettingsPainting.Rounded(rect, 6);
            g.FillPath(bg, path);
        }

        var color = _closeHover
            ? (light ? Color.FromArgb(255, 69, 58) : Color.FromArgb(255, 120, 130))
            : _palette.Muted;
        using var pen = new Pen(color, 1.7f);
        int cx = rect.Width / 2, cy = rect.Height / 2;
        g.DrawLine(pen, cx - 5, cy - 5, cx + 5, cy + 5);
        g.DrawLine(pen, cx + 5, cy - 5, cx - 5, cy + 5);
    }

    private void ApplyTheme(SettingsPalette palette)
    {
        if (ReferenceEquals(_palette, palette) && BackColor == palette.Bg)
            return;

        _palette = palette;
        SuspendLayout();
        BackColor = palette.Bg;
        ForeColor = palette.Text;
        _header.BackColor = palette.Bg;

        foreach (Control control in AllControls(this))
        {
            switch (control)
            {
                case SectionHeader section:
                    section.ApplyPalette(palette);
                    break;
                case RoundedField field:
                    field.ApplyPalette(palette);
                    break;
                case ToggleSwitch toggle:
                    toggle.ApplyPalette(palette);
                    break;
                case SegmentedControl segments:
                    segments.ApplyPalette(palette);
                    break;
                case ThemedButton button:
                    button.ApplyPalette(palette);
                    break;
                case LinkLabel link:
                    link.LinkColor = palette.Accent;
                    link.ActiveLinkColor = palette.Accent;
                    link.VisitedLinkColor = palette.Accent;
                    link.ForeColor = palette.Accent;
                    break;
                case Panel panel when (panel.Tag as string) == "separator":
                    panel.BackColor = palette.Divider;
                    break;
                case Label label:
                    label.ForeColor = (label.Tag as string) switch
                    {
                        "accent" => palette.Accent,
                        "muted" => palette.Muted,
                        _ => palette.Muted
                    };
                    break;
            }
        }

        foreach (Control control in _header.Controls)
        {
            if (control is Label label)
                label.ForeColor = label.Font.Size >= 12f ? palette.Text : palette.Muted;
        }

        if (_status.ForeColor != Color.Orange && _status.ForeColor != palette.Accent)
            _status.ForeColor = palette.Muted;

        ResumeLayout(performLayout: false);
        _header.Invalidate();
        _closeBtn.Invalidate();
        Invalidate();
    }

    private static IEnumerable<Control> AllControls(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (var nested in AllControls(child))
                yield return nested;
        }
    }

    private void SetStatus(string text, bool accent = false)
    {
        _status.ForeColor = accent ? _palette.Accent : Color.Orange;
        _status.Text = text;
    }

    private void HotkeyBox_KeyDown(object? sender, KeyEventArgs e)
    {
        e.SuppressKeyPress = true;
        e.Handled = true;

        bool win = (GetAsyncKeyState((int)Keys.LWin) & 0x8000) != 0 || (GetAsyncKeyState((int)Keys.RWin) & 0x8000) != 0;

        if (e.KeyCode is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin)
            return;

        if (e.KeyCode == Keys.Escape && !e.Control && !e.Alt && !e.Shift && !win)
        {
            CancelAndClose();
            return;
        }

        var parts = new List<string>();
        if (e.Control) parts.Add("Ctrl");
        if (e.Alt) parts.Add("Alt");
        if (e.Shift) parts.Add("Shift");
        if (win) parts.Add("Win");
        if (e.KeyCode != Keys.None)
            parts.Add(HotkeySetting.KeyToString(e.KeyCode));

        if (parts.Count >= 2)
        {
            var next = new HotkeySetting
            {
                Ctrl = e.Control,
                Alt = e.Alt,
                Shift = e.Shift,
                Win = win,
                Key = e.KeyCode
            };
            _pendingHotkey = next;
            _hotkeyField.Box.Text = next.DisplayString();
            SetStatus("Bereit zum Speichern.", accent: true);
        }
        else
        {
            SetStatus("Nutze einen Modifier (Ctrl/Alt/Shift/Win) + Taste.");
        }
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private void BrowseFolder()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Screenshot-Ordner auswählen",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(_folderField.Box.Text) ? _folderField.Box.Text : AppSettings.DefaultSaveFolder(),
            ShowNewFolderButton = true
        };
        if (dlg.ShowDialog(this) == DialogResult.OK)
            _folderField.Box.Text = dlg.SelectedPath;
    }

    private void OpenFolderFromInput()
    {
        try
        {
            string folder = string.IsNullOrWhiteSpace(_folderField.Box.Text)
                ? AppSettings.DefaultSaveFolder()
                : Environment.ExpandEnvironmentVariables(_folderField.Box.Text.Trim());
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

    private void OpenUploadSettings()
    {
        using var dlg = new UploadSettingsForm(_pendingUpload, ThemeResolver.Resolve(IndexToThemeMode(_themeSegments.SelectedIndex)));
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _pendingUpload = dlg.Result.Clone();
            SetStatus("Upload-Ziel aktualisiert. Mit Speichern uebernehmen.", accent: true);
        }
    }

    private void SaveSettings()
    {
        if (!_pendingHotkey.IsValid)
        {
            SetStatus("Ungültiger Hotkey. Beispiel: Ctrl + Shift + S");
            return;
        }

        string folder = _folderField.Box.Text.Trim();
        if (string.IsNullOrWhiteSpace(folder))
            folder = AppSettings.DefaultSaveFolder();

        UpdatedSettings = new AppSettings
        {
            Hotkey = _pendingHotkey.Clone(),
            SaveFolder = folder,
            AutoStart = _autostartToggle.IsOn,
            QuickCopyMode = !_editorToggle.IsOn,
            ThemeMode = IndexToThemeMode(_themeSegments.SelectedIndex),
            AutoUpdate = _autoUpdateToggle.IsOn,
            Upload = _pendingUpload.Clone(),
            TrustedPlugins = new Dictionary<string, string>(_current.TrustedPlugins, StringComparer.OrdinalIgnoreCase)
        };

        DialogResult = DialogResult.OK;
        Close();
    }

    private void CancelAndClose()
    {
        DialogResult = DialogResult.Cancel;
        Close();
    }

    private static ThemeMode IndexToThemeMode(int index) => index switch
    {
        1 => ThemeMode.Light,
        2 => ThemeMode.System,
        _ => ThemeMode.Dark
    };

    private static int ThemeModeToIndex(ThemeMode mode) => mode switch
    {
        ThemeMode.Light => 1,
        ThemeMode.System => 2,
        _ => 0
    };
}

// ---------------------------------------------------------------------------
// Shared visual language for the settings dialog (CrispSuite Fluent).

