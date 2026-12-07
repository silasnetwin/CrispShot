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

        Text = "Einstellungen - CrispShot";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(520, 452);
        KeyPreview = true;

        var hotkeyLabel = new Label
        {
            Text = "Tastenkombination (Klick ins Feld, dann Tasten drücken):",
            AutoSize = false,
            Location = new Point(16, 14),
            Size = new Size(488, 20)
        };

        _hotkeyInput = new TextBox
        {
            Location = new Point(16, 38),
            Size = new Size(488, 28),
            ReadOnly = true,
            Text = _pendingHotkey.DisplayString(),
            Font = new Font("Segoe UI", 11f)
        };

        _status = new Label
        {
            Text = $"Aktuell: {_pendingHotkey.DisplayString()}",
            AutoSize = false,
            Location = new Point(16, 70),
            Size = new Size(488, 20),
            ForeColor = Color.DimGray
        };

        var folderLabel = new Label
        {
            Text = "Standard-Speicherordner für Screenshots:",
            AutoSize = false,
            Location = new Point(16, 104),
            Size = new Size(488, 20)
        };

        _folderInput = new TextBox
        {
            Location = new Point(16, 128),
            Size = new Size(320, 26),
            Text = current.ResolveSaveFolder(),
            Font = new Font("Segoe UI", 9.5f)
        };

        var browse = new Button
        {
            Text = "Durchsuchen...",
            Location = new Point(344, 126),
            Size = new Size(96, 28)
        };
        browse.Click += (_, _) => BrowseFolder();

        var openFolder = new Button
        {
            Text = "Öffnen",
            Location = new Point(446, 126),
            Size = new Size(58, 28)
        };
        openFolder.Click += (_, _) => OpenFolderFromInput();

        _showEditor = new CheckBox
        {
            Text = "Editor-Leiste nach Auswahl anzeigen (empfohlen)",
            Location = new Point(16, 176),
            Size = new Size(488, 24),
            Checked = !current.QuickCopyMode
        };

        var quickHint = new Label
        {
            Text = "Wenn deaktiviert, wird die Auswahl sofort in die Zwischenablage kopiert (Schnell-Modus).",
            AutoSize = false,
            Location = new Point(34, 198),
            Size = new Size(470, 34),
            ForeColor = Color.DimGray
        };

        _autoStart = new CheckBox
        {
            Text = "Mit Windows starten (Autostart)",
            Location = new Point(16, 236),
            Size = new Size(488, 24),
            Checked = current.AutoStart
        };

        var themeLabel = new Label
        {
            Text = "Erscheinungsbild:",
            AutoSize = false,
            Location = new Point(16, 276),
            Size = new Size(140, 24),
            TextAlign = ContentAlignment.MiddleLeft
        };

        _themeMode = new ComboBox
        {
            Location = new Point(160, 274),
            Size = new Size(180, 28),
            DropDownStyle = ComboBoxStyle.DropDownList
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

        var themeHint = new Label
        {
            Text = "\"System\" übernimmt automatisch die Windows-Einstellung (wie bei Apple: Hell/Dunkel je nach System).",
            AutoSize = false,
            Location = new Point(34, 304),
            Size = new Size(470, 34),
            ForeColor = Color.DimGray
        };

        _autoUpdate = new CheckBox
        {
            Text = "Automatisch nach Updates suchen",
            Location = new Point(16, 344),
            Size = new Size(488, 24),
            Checked = current.AutoUpdate
        };

        _save = new Button { Text = "Speichern", Location = new Point(330, 392), Size = new Size(86, 32) };
        var cancel = new Button { Text = "Abbrechen", Location = new Point(422, 392), Size = new Size(82, 32), DialogResult = DialogResult.Cancel };

        _save.Click += (_, _) => SaveAndClose();

        Controls.AddRange([hotkeyLabel, _hotkeyInput, _status, folderLabel, _folderInput, browse, openFolder, _showEditor, quickHint, _autoStart, themeLabel, _themeMode, themeHint, _autoUpdate, _save, cancel]);
        AcceptButton = _save;
        CancelButton = cancel;
        ApplyTheme(ThemeResolver.Resolve(current.ThemeMode));
    }

    private void ApplyTheme(EffectiveTheme theme)
    {
        var p = UiPalette.For(theme);
        BackColor = p.WindowBg;
        ForeColor = p.WindowFg;

        foreach (Control c in Controls)
        {
            switch (c)
            {
                case TextBox tb:
                    tb.BackColor = p.InputBg;
                    tb.ForeColor = p.InputFg;
                    break;
                case Button btn:
                    btn.FlatStyle = theme == EffectiveTheme.Dark ? FlatStyle.Flat : FlatStyle.Standard;
                    if (theme == EffectiveTheme.Dark)
                    {
                        btn.BackColor = p.ButtonBg;
                        btn.ForeColor = p.ButtonFg;
                        btn.FlatAppearance.BorderColor = p.ButtonBorder;
                    }
                    break;
                case ComboBox cb:
                    cb.BackColor = p.InputBg;
                    cb.ForeColor = p.InputFg;
                    break;
                case CheckBox:
                    c.ForeColor = p.WindowFg;
                    break;
                case Label lbl:
                    // Keep hint/status muted labels muted but readable in both themes.
                    if (lbl.ForeColor == Color.DimGray || lbl.ForeColor == p.WindowMuted)
                        lbl.ForeColor = p.WindowMuted;
                    else
                        lbl.ForeColor = p.WindowFg;
                    break;
            }
        }

        // Status label has semantic color (green/orange) set dynamically; only normalize when neutral.
        if (_status.ForeColor != Color.DarkGreen && _status.ForeColor != Color.DarkOrange &&
            _status.ForeColor != Color.SeaGreen && _status.ForeColor != Color.Orange)
        {
            _status.ForeColor = p.WindowMuted;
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
        _status.ForeColor = next.IsValid ? Color.DarkGreen : Color.DarkOrange;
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

