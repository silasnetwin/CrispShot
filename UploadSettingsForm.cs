using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace CrispShot;

public sealed class UploadSettingsForm : Form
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

    private readonly UploadSettings _working;
    private SettingsPalette _palette;
    private readonly Panel _header;
    private readonly Panel _closeBtn;
    private bool _closeHover;
    private readonly SegmentedControl _targetSegments;
    private readonly Panel _webhookPanel;
    private readonly Panel _nextcloudPanel;
    private readonly Panel _s3Panel;
    private readonly Label _status;
    private readonly ThemedButton _saveBtn;
    private readonly ThemedButton _cancelBtn;
    private readonly ThemedButton _historyBtn;

    // Webhook
    private readonly RoundedField _whUrl;
    private readonly RoundedField _whFieldName;
    private readonly RoundedField _whJsonPath;
    private readonly RoundedField _whHeaders;
    // Nextcloud
    private readonly RoundedField _ncUrl;
    private readonly RoundedField _ncUser;
    private readonly RoundedField _ncPass;
    private readonly RoundedField _ncFolder;
    private readonly ToggleSwitch _ncShare;
    // S3
    private readonly RoundedField _s3Endpoint;
    private readonly RoundedField _s3Region;
    private readonly RoundedField _s3Bucket;
    private readonly RoundedField _s3Access;
    private readonly RoundedField _s3Secret;
    private readonly RoundedField _s3Prefix;
    private readonly RoundedField _s3PublicBase;
    private readonly ToggleSwitch _s3PathStyle;
    // common
    private readonly ToggleSwitch _copyLinkToggle;
    private readonly ToggleSwitch _historyToggle;

    public UploadSettings Result { get; private set; }

    public UploadSettingsForm(UploadSettings current, EffectiveTheme theme)
    {
        _working = current.Clone();
        Result = current.Clone();
        _palette = SettingsPalette.For(theme);

        Text = "CrispShot Upload";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(640, 700);
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
        KeyPreview = true;
        DoubleBuffered = true;

        _header = new BufferedPanel { Dock = DockStyle.Top, Height = 52 };
        _header.Paint += Header_Paint;
        _header.MouseDown += Header_MouseDown;
        var title = new Label { Text = "CrispShot", Font = new Font("Segoe UI Semibold", 12.5f, FontStyle.Bold), AutoSize = true, Location = new Point(18, 14), BackColor = Color.Transparent };
        title.MouseDown += Header_MouseDown;
        var subtitle = new Label { Text = "Schnell-Upload & Link teilen", UseMnemonic = false, Font = new Font("Segoe UI", 9.5f), AutoSize = true, Location = new Point(104, 17), BackColor = Color.Transparent };
        subtitle.MouseDown += Header_MouseDown;
        _closeBtn = new Panel { Size = new Size(40, 32), Location = new Point(ClientSize.Width - 46, 10), BackColor = Color.Transparent };
        _closeBtn.Paint += CloseBtn_Paint;
        _closeBtn.MouseEnter += (_, _) => { _closeHover = true; _closeBtn.Invalidate(); };
        _closeBtn.MouseLeave += (_, _) => { _closeHover = false; _closeBtn.Invalidate(); };
        _closeBtn.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        _header.Controls.AddRange(new Control[] { title, subtitle, _closeBtn });
        _header.Resize += (_, _) => _closeBtn.Location = new Point(_header.Width - _closeBtn.Width - 8, 10);

        const int left = 24;
        const int inputX = 190;
        const int inputW = 420;
        int y = 70;

        Controls.Add(_header);
        Controls.Add(new SectionHeader("ZIEL") { Location = new Point(left, y), Width = 592 }); y += 30;
        _targetSegments = new SegmentedControl(new[] { "Webhook", "Nextcloud", "S3 kompatibel" }) { Location = new Point(left, y), Size = new Size(360, 30) };
        _targetSegments.SelectedIndex = _working.TargetType switch { UploadTargetType.Nextcloud => 1, UploadTargetType.S3Compatible => 2, _ => 0 };
        _targetSegments.SelectionChanged += () => { ApplyTargetToWorking(); ShowTargetPanel(); };
        Controls.Add(_targetSegments);
        y += 44;

        // Webhook panel
        _webhookPanel = new Panel { Location = new Point(0, y), Size = new Size(640, 220), BackColor = Color.Transparent };
        _whUrl = MakeField(_webhookPanel, "Webhook URL", _working.WebhookUrl, 0, inputX, inputW);
        _whFieldName = MakeField(_webhookPanel, "Datei-Feldname", _working.WebhookFieldName, 40, inputX, 180);
        _whJsonPath = MakeField(_webhookPanel, "Response URL JSON-Pfad", _working.WebhookResponseUrlJsonPath, 80, inputX, 180);
        _whHeaders = MakeField(_webhookPanel, "Header (Name: Wert)", _working.WebhookHeaders, 120, inputX, inputW);
        AddHint(_webhookPanel, "POST multipart/form-data. JSON-Pfad z.B. 'url' oder 'data.link'. Leer = Antwort als URL.", left, 160);
        Controls.Add(_webhookPanel);

        // Nextcloud panel
        _nextcloudPanel = new Panel { Location = new Point(0, y), Size = new Size(640, 240), BackColor = Color.Transparent, Visible = false };
        _ncUrl = MakeField(_nextcloudPanel, "Nextcloud URL", _working.NextcloudBaseUrl, 0, inputX, inputW);
        _ncUser = MakeField(_nextcloudPanel, "Benutzername", _working.NextcloudUsername, 40, inputX, 200);
        _ncPass = MakeField(_nextcloudPanel, "App-Passwort", _working.NextcloudAppPassword, 80, inputX, 200);
        _ncPass.Box.UseSystemPasswordChar = true;
        _ncFolder = MakeField(_nextcloudPanel, "Remote-Ordner", _working.NextcloudRemoteFolder, 120, inputX, 200);
        _ncShare = new ToggleSwitch { Location = new Point(inputX, 168), IsOn = _working.NextcloudCreatePublicShare };
        _nextcloudPanel.Controls.Add(_ncShare);
        _nextcloudPanel.Controls.Add(MakeLabel("Öffentlichen Link erstellen", inputX + 50, 170));
        AddHint(_nextcloudPanel, "Upload per WebDAV, danach öffentlicher Share-Link per OCS API.", left, 200);
        Controls.Add(_nextcloudPanel);

        // S3 panel
        _s3Panel = new Panel { Location = new Point(0, y), Size = new Size(640, 330), BackColor = Color.Transparent, Visible = false };
        _s3Endpoint = MakeField(_s3Panel, "Endpoint URL", _working.S3Endpoint, 0, inputX, inputW);
        _s3Region = MakeField(_s3Panel, "Region", _working.S3Region, 40, inputX, 160);
        _s3Bucket = MakeField(_s3Panel, "Bucket", _working.S3Bucket, 80, inputX, 200);
        _s3Access = MakeField(_s3Panel, "Access Key", _working.S3AccessKey, 120, inputX, 260);
        _s3Secret = MakeField(_s3Panel, "Secret Key", _working.S3SecretKey, 160, inputX, 260);
        _s3Secret.Box.UseSystemPasswordChar = true;
        _s3Prefix = MakeField(_s3Panel, "Prefix (optional)", _working.S3Prefix, 200, inputX, 200);
        _s3PublicBase = MakeField(_s3Panel, "Public Base URL (optional)", _working.S3PublicBaseUrl, 240, inputX, inputW);
        _s3PathStyle = new ToggleSwitch { Location = new Point(inputX, 288), IsOn = _working.S3UsePathStyle };
        _s3Panel.Controls.Add(_s3PathStyle);
        _s3Panel.Controls.Add(MakeLabel("Path-Style URL (fuer MinIO etc.)", inputX + 50, 290));
        Controls.Add(_s3Panel);

        int bottomY = y + 340;
        Controls.Add(new Panel { Location = new Point(left, bottomY), Size = new Size(592, 1), Tag = "separator", BackColor = Color.Transparent });
        bottomY += 16;
        Controls.Add(new SectionHeader("VERHALTEN") { Location = new Point(left, bottomY), Width = 592 }); bottomY += 30;
        _copyLinkToggle = new ToggleSwitch { Location = new Point(left, bottomY), IsOn = _working.CopyLinkToClipboard };
        Controls.Add(_copyLinkToggle);
        Controls.Add(MakeLabel("Link nach Upload in Zwischenablage kopieren", left + 50, bottomY + 2));
        bottomY += 40;
        _historyToggle = new ToggleSwitch { Location = new Point(left, bottomY), IsOn = _working.SaveHistory };
        Controls.Add(_historyToggle);
        Controls.Add(MakeLabel("Lokalen Upload-Verlauf speichern", left + 50, bottomY + 2));

        bottomY += 56;
        _status = new Label { Text = "", AutoSize = true, Location = new Point(260, bottomY + 8), BackColor = Color.Transparent, ForeColor = _palette.Muted };
        _saveBtn = new ThemedButton("Speichern", ThemedButtonLook.Accent) { Location = new Point(left, bottomY), Size = new Size(110, 34) };
        _saveBtn.Click += (_, _) => Save();
        _cancelBtn = new ThemedButton("Abbrechen") { Location = new Point(142, bottomY + 1), Size = new Size(100, 32) };
        _cancelBtn.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        _historyBtn = new ThemedButton("Verlauf öffnen") { Location = new Point(250, bottomY + 1), Size = new Size(120, 32) };
        _historyBtn.Click += (_, _) => OpenHistory();
        Controls.AddRange(new Control[] { _status, _saveBtn, _cancelBtn, _historyBtn });

        ApplyTheme(_palette);
        ShowTargetPanel();
    }

    private Label MakeLabel(string text, int x, int y) => new() { Text = text, AutoSize = true, Location = new Point(x, y), BackColor = Color.Transparent, ForeColor = _palette.Muted };

    private void AddHint(Panel panel, string text, int x, int y)
    {
        panel.Controls.Add(new Label { Text = text, AutoSize = true, Location = new Point(x, y), BackColor = Color.Transparent, ForeColor = _palette.Muted, Font = new Font("Segoe UI", 8.25f) });
    }

    private RoundedField MakeField(Panel panel, string label, string value, int top, int inputX, int width)
    {
        panel.Controls.Add(MakeLabel(label, 24, top + 6));
        var field = new RoundedField(value ?? "") { Location = new Point(inputX, top), Size = new Size(width, 32) };
        field.Box.BorderStyle = BorderStyle.None;
        panel.Controls.Add(field);
        return field;
    }

    private void ApplyTargetToWorking()
    {
        _working.TargetType = _targetSegments.SelectedIndex switch { 1 => UploadTargetType.Nextcloud, 2 => UploadTargetType.S3Compatible, _ => UploadTargetType.Webhook };
    }

    private void ShowTargetPanel()
    {
        ApplyTargetToWorking();
        _webhookPanel.Visible = _working.TargetType == UploadTargetType.Webhook;
        _nextcloudPanel.Visible = _working.TargetType == UploadTargetType.Nextcloud;
        _s3Panel.Visible = _working.TargetType == UploadTargetType.S3Compatible;
    }

    private void Save()
    {
        ApplyTargetToWorking();
        _working.WebhookUrl = _whUrl.Box.Text.Trim();
        _working.WebhookFieldName = _whFieldName.Box.Text.Trim();
        _working.WebhookResponseUrlJsonPath = _whJsonPath.Box.Text.Trim();
        _working.WebhookHeaders = _whHeaders.Box.Text.Trim();
        _working.NextcloudBaseUrl = _ncUrl.Box.Text.Trim();
        _working.NextcloudUsername = _ncUser.Box.Text.Trim();
        _working.NextcloudAppPassword = _ncPass.Box.Text;
        _working.NextcloudRemoteFolder = _ncFolder.Box.Text.Trim();
        _working.NextcloudCreatePublicShare = _ncShare.IsOn;
        _working.S3Endpoint = _s3Endpoint.Box.Text.Trim();
        _working.S3Region = _s3Region.Box.Text.Trim();
        _working.S3Bucket = _s3Bucket.Box.Text.Trim();
        _working.S3AccessKey = _s3Access.Box.Text.Trim();
        _working.S3SecretKey = _s3Secret.Box.Text;
        _working.S3Prefix = _s3Prefix.Box.Text.Trim();
        _working.S3PublicBaseUrl = _s3PublicBase.Box.Text.Trim();
        _working.S3UsePathStyle = _s3PathStyle.IsOn;
        _working.CopyLinkToClipboard = _copyLinkToggle.IsOn;
        _working.SaveHistory = _historyToggle.IsOn;

        try
        {
            UploadService.Validate(_working);
        }
        catch (Exception ex)
        {
            _status.ForeColor = Color.Orange;
            _status.Text = ex.Message;
            return;
        }

        Result = _working.Clone();
        DialogResult = DialogResult.OK;
        Close();
    }

    private void OpenHistory()
    {
        try
        {
            string path = UploadService.HistoryLocation;
            string dir = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(dir);
            if (!File.Exists(path)) File.WriteAllText(path, "[]");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _status.ForeColor = Color.Orange;
            _status.Text = "Verlauf konnte nicht geoeffnet werden: " + ex.Message;
        }
    }

    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x02000000; return cp; } }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try { int pref = DWMWCP_ROUND; DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int)); } catch { }
    }
    protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e); using var pen = new Pen(_palette.Border); e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1); }
    private void Header_Paint(object? sender, PaintEventArgs e) { e.Graphics.Clear(_palette.Bg); using var pen = new Pen(_palette.Border); e.Graphics.DrawLine(pen, 0, _header.Height - 1, _header.Width, _header.Height - 1); }
    private void Header_MouseDown(object? sender, MouseEventArgs e) { if (e.Button != MouseButtons.Left) return; ReleaseCapture(); SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero); }
    private void CloseBtn_Paint(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        bool light = SettingsPainting.IsLight(_palette.Bg);
        if (_closeHover) { using var bg = new SolidBrush(light ? Color.FromArgb(255, 232, 232) : Color.FromArgb(52, 40, 46)); using var path = SettingsPainting.Rounded(_closeBtn.ClientRectangle, 6); g.FillPath(bg, path); }
        var color = _closeHover ? (light ? Color.FromArgb(255, 69, 58) : Color.FromArgb(255, 120, 130)) : _palette.Muted;
        using var pen = new Pen(color, 1.7f); int cx = _closeBtn.Width / 2, cy = _closeBtn.Height / 2;
        g.DrawLine(pen, cx - 5, cy - 5, cx + 5, cy + 5); g.DrawLine(pen, cx + 5, cy - 5, cx - 5, cy + 5);
    }

    private void ApplyTheme(SettingsPalette palette)
    {
        _palette = palette;
        BackColor = palette.Bg; ForeColor = palette.Text; _header.BackColor = palette.Bg;
        foreach (Control c in AllControls(this))
        {
            switch (c)
            {
                case SectionHeader s: s.ApplyPalette(palette); break;
                case RoundedField f: f.ApplyPalette(palette); break;
                case ToggleSwitch t: t.ApplyPalette(palette); break;
                case SegmentedControl sc: sc.ApplyPalette(palette); break;
                case ThemedButton b: b.ApplyPalette(palette); break;
                case Panel p when (p.Tag as string) == "separator": p.BackColor = palette.Divider; break;
                case Label l when l.Parent == _header: l.ForeColor = l.Font.Size >= 12f ? palette.Text : palette.Muted; break;
                case Label l: l.ForeColor = palette.Muted; break;
            }
        }
        _status.ForeColor = palette.Muted;
        _header.Invalidate(); _closeBtn.Invalidate(); Invalidate();
    }

    private static IEnumerable<Control> AllControls(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (var nested in AllControls(child)) yield return nested;
        }
    }
}
