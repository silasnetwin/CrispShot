using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CrispShot;

internal sealed class CrispShotPlugin
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string TargetApp { get; set; } = "";
    public string Version { get; set; } = "";
    public string EntryType { get; set; } = "";
    public string ScriptOrPayload { get; set; } = "";
}

internal static class CrispShotPluginRuntime
{
    private static readonly string SuiteDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispSuite");
    private static readonly string ActivePath = Path.Combine(SuiteDir, "active-plugins.json");
    private static readonly object _gate = new();
    private static List<CrispShotPlugin> _plugins = new();
    private static FileSystemWatcher? _watcher;
    private static System.Threading.Timer? _debounce;

    public static bool MacFrameEnabled;
    public static bool MarkdownLinkEnabled;
    public static bool QrTextExtractEnabled;
    public static bool StudioFrameEnabled;
    public static bool PrivacyBlurEnabled;
    public static bool QuickUploadEnabled;

    public static void Start()
    {
        Reload();
        try
        {
            Directory.CreateDirectory(SuiteDir);
            _watcher = new FileSystemWatcher(SuiteDir, "active-plugins.json")
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                IncludeSubdirectories = false,
                EnableRaisingEvents = true
            };
            _watcher.Changed += OnPluginFileChanged;
            _watcher.Created += OnPluginFileChanged;
            _watcher.Renamed += OnPluginFileChanged;
            _watcher.Deleted += OnPluginFileChanged;
        }
        catch
        {
            try { _watcher?.Dispose(); } catch { }
            _watcher = null;
        }
    }

    public static void Stop()
    {
        try
        {
            if (_watcher != null)
            {
                _watcher.EnableRaisingEvents = false;
                _watcher.Changed -= OnPluginFileChanged;
                _watcher.Created -= OnPluginFileChanged;
                _watcher.Renamed -= OnPluginFileChanged;
                _watcher.Deleted -= OnPluginFileChanged;
                _watcher.Dispose();
                _watcher = null;
            }
        }
        catch { }

        try { _debounce?.Dispose(); } catch { }
        _debounce = null;
    }

    private static void OnPluginFileChanged(object sender, FileSystemEventArgs e) => Debounce();

    private static void Debounce()
    {
        try { _debounce?.Dispose(); } catch { }
        _debounce = new System.Threading.Timer(_ =>
        {
            try { Reload(); }
            finally
            {
                try { _debounce?.Dispose(); } catch { }
                _debounce = null;
            }
        }, null, 250, Timeout.Infinite);
    }

    public static void Reload()
    {
        try
        {
            if (!File.Exists(ActivePath)) { lock (_gate) _plugins = new(); ApplyFlags(); return; }
            var json = File.ReadAllText(ActivePath);
            var list = JsonSerializer.Deserialize<List<CrispShotPlugin>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
            lock (_gate) _plugins = list.Where(p => string.Equals(p.TargetApp, "CrispShot", StringComparison.OrdinalIgnoreCase)).ToList();
        }
        catch { lock (_gate) _plugins = new(); }
        ApplyFlags();
    }

    private static void ApplyFlags()
    {
        List<CrispShotPlugin> snap; lock (_gate) snap = _plugins.ToList();
        MacFrameEnabled = snap.Any(p => p.Id.Equals("crispshot-macos-frame", StringComparison.OrdinalIgnoreCase));
        MarkdownLinkEnabled = snap.Any(p => p.Id.Equals("crispshot-markdown-link", StringComparison.OrdinalIgnoreCase));
        QrTextExtractEnabled = snap.Any(p => p.Id.Equals("crispshot-qr-text-extract", StringComparison.OrdinalIgnoreCase));

        bool studioPlugin = snap.Any(p => p.Id.Equals("crispshot-studio-frame-blur", StringComparison.OrdinalIgnoreCase));
        StudioFrameEnabled = studioPlugin;
        PrivacyBlurEnabled = studioPlugin;

        QuickUploadEnabled = snap.Any(p => p.Id.Equals("crispshot-quick-upload-link", StringComparison.OrdinalIgnoreCase));
    }

    public static List<CrispShotPlugin> Snapshot() { lock (_gate) return _plugins.ToList(); }

    public static Bitmap ApplyStudioFrame(Bitmap source)
    {
        int pad = 56;
        int radius = 18;
        int shadow = 28;
        int outerW = source.Width + pad * 2 + shadow * 2;
        int outerH = source.Height + pad * 2 + shadow * 2;
        var bmp = new Bitmap(outerW, outerH, PixelFormat.Format32bppArgb);
        try
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                var bgRect = new Rectangle(0, 0, outerW, outerH);
                using (var lg = new LinearGradientBrush(bgRect, Color.FromArgb(255, 244, 244, 246), Color.FromArgb(255, 224, 226, 232), LinearGradientMode.ForwardDiagonal))
                    g.FillRectangle(lg, bgRect);

                // subtle center glow
                using (var glowPath = new GraphicsPath())
                {
                    glowPath.AddEllipse(outerW / 2 - outerW / 3, outerH / 2 - outerH / 3, outerW * 2 / 3, outerH * 2 / 3);
                    using var pgb = new PathGradientBrush(glowPath) { CenterColor = Color.FromArgb(90, 255, 255, 255), SurroundColors = new[] { Color.FromArgb(0, 255, 255, 255) } };
                    g.FillPath(pgb, glowPath);
                }

                var cardRect = new Rectangle(shadow + pad, shadow + pad, source.Width, source.Height);
                // soft shadow
                for (int i = shadow; i > 0; i -= 2)
                {
                    int alpha = (int)(22 * (1.0 - (double)i / shadow));
                    using var sb = new SolidBrush(Color.FromArgb(alpha, 20, 22, 30));
                    var sr = new Rectangle(cardRect.X - i / 2, cardRect.Y + i / 3, cardRect.Width + i, cardRect.Height + i);
                    FillRoundRect(g, sb, sr, radius + i / 3);
                }

                using (var path = RoundPath(cardRect, radius))
                {
                    g.SetClip(path);
                    g.DrawImage(source, cardRect.X, cardRect.Y, source.Width, source.Height);
                    g.ResetClip();
                    using var border = new Pen(Color.FromArgb(80, 255, 255, 255), 1);
                    g.DrawPath(border, path);
                }
            }
            return bmp;
        }
        catch
        {
            bmp.Dispose();
            throw;
        }
    }

    private static void FillRoundRect(Graphics g, Brush b, Rectangle r, int radius)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        using var path = RoundPath(r, Math.Max(1, radius));
        g.FillPath(b, path);
    }
    public static Bitmap ApplyMacFrame(Bitmap source)
    {
        // Wrap screenshot with rounded corners, macOS title bar, shadow, gradient background
        int pad = 56;
        int titleH = 40;
        int radius = 14;
        int shadow = 28;
        int outerW = source.Width + pad * 2 + shadow * 2;
        int outerH = source.Height + pad * 2 + titleH + shadow * 2;
        var bmp = new Bitmap(outerW, outerH, PixelFormat.Format32bppArgb);
        try
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.Clear(Color.Transparent);

                // gradient background
                var bgRect = new Rectangle(0, 0, outerW, outerH);
                using (var lg = new LinearGradientBrush(bgRect, Color.FromArgb(255, 30, 31, 41), Color.FromArgb(255, 15, 17, 24), 45f))
                    g.FillRectangle(lg, bgRect);

                // shadow
                var cardRect = new Rectangle(shadow + pad, shadow + pad, source.Width, source.Height + titleH);
                for (int i = shadow; i > 0; i -= 2)
                {
                    int alpha = (int)(18 * (1.0 - (double)i / shadow));
                    using var sp = new Pen(Color.FromArgb(alpha, 0, 0, 0), 2);
                    var sr = new Rectangle(cardRect.X - i / 2, cardRect.Y - i / 2 + 3, cardRect.Width + i, cardRect.Height + i);
                    DrawRoundRect(g, sp, sr, radius + i / 3);
                }

                // card background
                using (var path = RoundPath(cardRect, radius))
                {
                    g.SetClip(path);
                    // title bar
                    using (var tb = new SolidBrush(Color.FromArgb(255, 54, 56, 66))) g.FillRectangle(tb, cardRect.X, cardRect.Y, cardRect.Width, titleH);
                    // dots
                    int dotY = cardRect.Y + (titleH - 12) / 2;
                    int dotX = cardRect.X + 16;
                    using (var r = new SolidBrush(Color.FromArgb(255, 255, 95, 86))) g.FillEllipse(r, dotX, dotY, 12, 12);
                    using (var yb = new SolidBrush(Color.FromArgb(255, 255, 189, 46))) g.FillEllipse(yb, dotX + 20, dotY, 12, 12);
                    using (var gb = new SolidBrush(Color.FromArgb(255, 39, 201, 63))) g.FillEllipse(gb, dotX + 40, dotY, 12, 12);
                    // title
                    using (var f = new Font("Segoe UI", 9f))
                    {
                        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                        using var titleBrush = new SolidBrush(Color.FromArgb(180, 240, 240, 245));
                        g.DrawString("CrispShot", f, titleBrush, new RectangleF(cardRect.X, cardRect.Y, cardRect.Width, titleH), sf);
                    }
                    // screenshot
                    g.DrawImage(source, cardRect.X, cardRect.Y + titleH, source.Width, source.Height);
                    g.ResetClip();
                    using var border = new Pen(Color.FromArgb(60, 255, 255, 255), 1);
                    g.DrawPath(border, path);
                }
            }
            return bmp;
        }
        catch
        {
            bmp.Dispose();
            throw;
        }
    }

    public static void CopyMarkdownLink(string savedPath)
    {
        try
        {
            var uri = new Uri(savedPath).AbsoluteUri; // file:///
            var md = $"![Screenshot]({uri})";
            Clipboard.SetText(md);
        }
        catch
        {
            try { Clipboard.SetText($"![Screenshot]({savedPath})"); } catch { }
        }
    }

    public static void TryExtractQrOrText(Bitmap bmp)
    {
        // Best-effort: no QR lib bundled; try to extract visible URL-like text via OCR if available, else copy file path hint.
        // We'll try Windows OCR (WinRT) via PowerShell as a lightweight no-dep approach.
        try
        {
            var temp = Path.Combine(Path.GetTempPath(), "crispshot_ocr_" + Guid.NewGuid().ToString("N") + ".png");
            bmp.Save(temp, ImageFormat.Png);
            var ps = "(Add-Type -AssemblyName System.Runtime.WindowsRuntime) | Out-Null; " +
                     "$null=[Windows.Media.Ocr.OcrEngine,Windows.Foundation,ContentType=WindowsRuntime]; " +
                     "$null=[Windows.Graphics.Imaging.BitmapDecoder,Windows.Foundation,ContentType=WindowsRuntime]; " +
                     "$null=[Windows.Storage.StorageFile,Windows.Foundation,ContentType=WindowsRuntime]; " +
                     "$file=[Windows.Storage.StorageFile]::GetFileFromPathAsync('" + temp.Replace("'", "''") + "').GetAwaiter().GetResult(); " +
                     "$stream=$file.OpenAsync([Windows.Storage.FileAccessMode]::Read).GetAwaiter().GetResult(); " +
                     "$decoder=[Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream).GetAwaiter().GetResult(); " +
                     "$bmp=$decoder.GetSoftwareBitmapAsync().GetAwaiter().GetResult(); " +
                     "$engine=[Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages(); " +
                     "$result=$engine.RecognizeAsync($bmp).GetAwaiter().GetResult(); " +
                     "$text=($result.Lines | ForEach-Object { $_.Text }) -join [Environment]::NewLine; " +
                     "[Console]::OutputEncoding=[System.Text.Encoding]::UTF8; Write-Output $text";
            var psi = new ProcessStartInfo { FileName = "powershell.exe", Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"" + ps.Replace("\"", "`\"") + "\"", UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
            using var proc = Process.Start(psi);
            if (proc == null) return;
            var output = proc.StandardOutput.ReadToEnd().Trim();
            proc.WaitForExit(8000);
            try { File.Delete(temp); } catch { }
            if (!string.IsNullOrWhiteSpace(output))
            {
                // prefer URL if found
                var m = Regex.Match(output, @"https?://[^\s]+");
                Clipboard.SetText(m.Success ? m.Value : output);
                MessageBox.Show(m.Success ? $"Link kopiert:\n{m.Value}" : "Text aus Screenshot kopiert.", "CrispShot Plugin", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                MessageBox.Show("Kein Text/QR-Link erkannt.", "CrispShot Plugin", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        catch (Exception ex)
        {
            try { MessageBox.Show("Text-Extraktion fehlgeschlagen: " + ex.Message, "CrispShot Plugin", MessageBoxButtons.OK, MessageBoxIcon.Warning); } catch { }
        }
    }

    private static GraphicsPath RoundPath(Rectangle r, int radius)
    {
        int d = radius * 2; var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90); path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.X, r.Bottom - d, d, d, 90, 90); path.CloseFigure(); return path;
    }
    private static void DrawRoundRect(Graphics g, Pen p, Rectangle r, int radius)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        using var path = RoundPath(r, Math.Max(1, radius)); g.DrawPath(p, path);
    }
}
