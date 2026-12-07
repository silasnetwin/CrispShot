namespace CrispShot;

public sealed class HotkeySettingsForm : Form
{
    private readonly TextBox _hotkeyInput;
    private readonly Label _status;
    private readonly Button _save;
    private readonly TextBox _folderInput;
    private readonly CheckBox _autoStart;
    private readonly CheckBox _showEditor;
    private readonly ComboBox _themeMode;
    private readonly CheckBox _autoUpdate;
    private readonly Button _cancel;
    private HotkeySetting _pendingHotkey;

    public AppSettings UpdatedSettings { get; private set; }

    public HotkeySettingsForm(AppSettings current)
    {
        _pendingHotkey = current.Hotkey.Clone();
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
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(500, 560);
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        KeyPreview = true;

        var title = new Label
        {
            Text = "Einstellungen",
            Font = new Font("Segoe UI Semibold", 16f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(20, 18)
        };

        var subtitle = new Label
        {
            Text = "CrispShot läuft im Hintergrund. Hotkey drücken, Bereich wählen, fertig.",
            Font = new Font("Segoe UI", 9f),
            AutoSize = false,
            Size = new Size(450, 20),
            Location = new Point(22, 52)
        };

        // --- Capture / Hotkey ---
        var hotkeyLabel = MakeLabel("Hotkey:", new Point(22, 92));
        _hotkeyInput = new TextBox
        {
            Location = new Point(140, 88),
            Size = new Size(230, 28),
            ReadOnly = true,
            Text = _pendingHotkey.DisplayString(),
            BorderStyle = BorderStyle.FixedSingle
        };

        var hotkeyHint = MakeHint("Klick ins Feld und Tastenkombination drücken.", new Point(140, 118), new Size(330, 18));

        _status = new Label
        {
            Text = $"Aktuell: {_pendingHotkey.DisplayString()}",
            AutoSize = false,
            Location = new Point(140, 136),
            Size = new Size(330, 18),
            Font = new Font("Segoe UI", 8.5f)
        };

        // --- Folder ---
        var folderLabel = MakeLabel("Speicherordner:", new Point(22, 170));
        _folderInput = new TextBox
        {
            Location = new Point(140, 166),
            Size = new Size(230, 28),
            Text = current.ResolveSaveFolder(),
            Font = new Font("Segoe UI", 9f),
            BorderStyle = BorderStyle.FixedSingle
        };

        var browse = MakeButton("Durchsuchen", new Point(378, 164), new Size(96, 30));
        browse.Click += (_, _) => BrowseFolder();

        var openFolder = MakeButton("Öffnen", new Point(378, 198), new Size(96, 30));
        openFolder.Click += (_, _) => OpenFolderFromInput();

        // --- Options ---
        _showEditor = MakeCheckBox("Editor-Leiste nach Auswahl anzeigen", new Point(22, 246));
        _showEditor.Checked = !current.QuickCopyMode;

        var editorHint = MakeHint("Aus: Auswahl wird sofort in die Zwischenablage kopiert (Schnell-Modus).", new Point(42, 270), new Size(430, 18));

        _autoStart = MakeCheckBox("Mit Windows starten (Autostart)", new Point(22, 302));
        _autoStart.Checked = current.AutoStart;

        _autoUpdate = MakeCheckBox("Automatisch nach Updates suchen", new Point(22, 332));
        _autoUpdate.Checked = current.AutoUpdate;

        // --- Appearance ---
        var themeLabel = MakeLabel("Darstellung:", new Point(22, 374));
        _themeMode = new ComboBox
        {
            Location = new Point(140, 370),
            Size = new Size(180, 28),
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat
        };
        _themeMode.Items.Add(new ThemeChoice("System", ThemeMode.System));
        _themeMode.Items.Add(new ThemeChoice("Hell", ThemeMode.Light));
        _themeMode.Items.Add(new ThemeChoice("Dunkel", ThemeMode.Dark));
        _themeMode.SelectedIndex = current.ThemeMode switch
        {
            ThemeMode.Light => 1,
            ThemeMode.Dark => 2,
            _ => 0
        };
        _themeMode.SelectedIndexChanged += (_, _) => ApplyTheme(SelectedThemeMode());

        var themeHint = MakeHint("\"System\" folgt der Windows-Einstellung automatisch.", new Point(140, 402), new Size(330, 18));

        // --- Buttons ---
        _save = new Button
        {
            Text = "Speichern",
            Location = new Point(278, 500),
            Size = new Size(100, 34),
            FlatStyle = FlatStyle.Flat
        };
        _save.FlatAppearance.BorderSize = 0;
        _save.Click += (_, _) => SaveAndClose();

        _cancel = new Button
        {
            Text = "Abbrechen",
            Location = new Point(386, 500),
            Size = new Size(92, 34),
            FlatStyle = FlatStyle.Flat,
            DialogResult = DialogResult.Cancel
        };
        _cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        Controls.AddRange([
            title, subtitle,
            hotkeyLabel, _hotkeyInput, hotkeyHint, _status,
            folderLabel, _folderInput, browse, openFolder,
            _showEditor, editorHint,
            _autoStart, _autoUpdate,
            themeLabel, _themeMode, themeHint,
            _save, _cancel
        ]);

        AcceptButton = _save;
        CancelButton = _cancel;

        ApplyTheme(current.ThemeMode);
    }

    private static Label MakeLabel(string text, Point location) => new()
    {
        Text = text,
        AutoSize = true,
        Location = location
    };

    private static Label MakeHint(string text, Point location, Size size) => new()
    {
        Text = text,
        AutoSize = false,
        Location = location,
        Size = size,
        Font = new Font("Segoe UI", 8.5f)
    };

    private static CheckBox MakeCheckBox(string text, Point location) => new()
    {
        Text = text,
        AutoSize = true,
        Location = location
    };

    private static Button MakeButton(string text, Point location, Size size)
    {
        var b = new Button
        {
            Text = text,
            Location = location,
            Size = size,
            FlatStyle = FlatStyle.Flat
        };
        b.FlatAppearance.BorderSize = 1;
        return b;
    }

    private ThemeMode SelectedThemeMode() => (_themeMode.SelectedItem as ThemeChoice)?.Mode ?? ThemeMode.System;

    private void ApplyTheme(ThemeMode mode)
    {
        bool light = ThemeResolver.Resolve(mode) == EffectiveTheme.Light;

        var bg = light ? Color.FromArgb(245, 245, 247) : Color.FromArgb(28, 28, 28);
        var fg = light ? Color.FromArgb(29, 29, 31) : Color.FromArgb(243, 243, 243);
        var fg2 = light ? Color.FromArgb(110, 110, 115) : Color.FromArgb(150, 150, 150);
        var fg3 = light ? Color.FromArgb(60, 60, 67) : Color.FromArgb(210, 210, 210);
        var inputBg = light ? Color.White : Color.FromArgb(40, 40, 40);
        var inputFg = light ? Color.FromArgb(29, 29, 31) : Color.FromArgb(243, 243, 243);
        var btnBg = light ? Color.White : Color.FromArgb(45, 45, 45);
        var btnFg = light ? Color.FromArgb(29, 29, 31) : Color.FromArgb(230, 230, 230);
        var btnBorder = light ? Color.FromArgb(210, 210, 215) : Color.FromArgb(70, 70, 70);
        var accent = light ? Color.FromArgb(0, 122, 255) : Color.FromArgb(0, 120, 212);

        BackColor = bg;
        ForeColor = fg;

        foreach (Control c in Controls)
        {
            switch (c)
            {
                case Button b when b == _save:
                    b.BackColor = accent;
                    b.ForeColor = Color.White;
                    b.FlatAppearance.BorderColor = accent;
                    b.FlatAppearance.BorderSize = 0;
                    break;
                case Button b:
                    b.BackColor = btnBg;
                    b.ForeColor = btnFg;
                    b.FlatAppearance.BorderColor = btnBorder;
                    b.FlatAppearance.BorderSize = 1;
                    break;
                case TextBox tb:
                    tb.BackColor = inputBg;
                    tb.ForeColor = inputFg;
                    break;
                case ComboBox cb:
                    cb.BackColor = inputBg;
                    cb.ForeColor = inputFg;
                    break;
                case CheckBox cb:
                    cb.ForeColor = fg;
                    cb.BackColor = Color.Transparent;
                    break;
                case Label lbl:
                    if (lbl.Font.Size >= 15f)
                        lbl.ForeColor = fg;
                    else if (lbl.Font.Size <= 8.5f)
                        lbl.ForeColor = (lbl == _status && (_status.ForeColor == Color.DarkGreen || _status.ForeColor == Color.DarkOrange || _status.ForeColor == Color.SeaGreen || _status.ForeColor == Color.Orange)) ? _status.ForeColor : fg2;
                    else if (lbl.Text is "Hotkey:" or "Speicherordner:" or "Darstellung:")
                        lbl.ForeColor = fg3;
                    else
                        lbl.ForeColor = fg2;
                    break;
            }
        }

        // Keep semantic status color if set.
        if (_status.ForeColor != Color.DarkGreen && _status.ForeColor != Color.DarkOrange &&
            _status.ForeColor != Color.SeaGreen && _status.ForeColor != Color.Orange)
        {
            _status.ForeColor = fg2;
        }
    }

    private sealed class ThemeChoice
    {
        public string Label { get; }
        public ThemeMode Mode { get; }
        public ThemeChoice(string label, ThemeMode mode) { Label = label; Mode = mode; }
        public override string ToString() => Label;
    }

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

        var selectedTheme = (_themeMode.SelectedItem as ThemeChoice)?.Mode ?? ThemeMode.System;

        UpdatedSettings = new AppSettings
        {
            Hotkey = _pendingHotkey.Clone(),
            SaveFolder = folder,
            AutoStart = _autoStart.Checked,
            QuickCopyMode = !_showEditor.Checked,
            ThemeMode = selectedTheme,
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
        _status.ForeColor = next.IsValid ? (ThemeResolver.Resolve(SelectedThemeMode()) == EffectiveTheme.Light ? Color.ForestGreen : Color.LightGreen)
                                        : Color.Orange;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);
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
