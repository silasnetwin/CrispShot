// CrispShot - fast Windows screenshot tool
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CrispShot;

internal static partial class CrispShotPluginRuntime
{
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
        catch (Exception ex)
        {
            AppLog.Warn("Could not copy a Markdown link to the clipboard.", ex);
            try { Clipboard.SetText($"![Screenshot]({savedPath})"); } catch { }
        }
    }

    /// <summary>
    /// Extracts text from a screenshot with the Windows OCR engine (no bundled QR decoder).
    /// Runs off the UI thread and returns a URL when the text contains one.
    /// </summary>
    public static async Task<string?> TryExtractTextAsync(Bitmap bmp)
    {
        string temp = Path.Combine(Path.GetTempPath(), "crispshot_ocr_" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            bmp.Save(temp, ImageFormat.Png);
            string output = (await RunOcrPowerShellAsync(temp).ConfigureAwait(false)).Trim();
            if (output.Length == 0) return null;
            var m = Regex.Match(output, @"https?://[^\s]+");
            return m.Success ? m.Value : output;
        }
        finally
        {
            try { File.Delete(temp); } catch { }
        }
    }

    private static async Task<string> RunOcrPowerShellAsync(string imagePath)
    {
        var ps = "(Add-Type -AssemblyName System.Runtime.WindowsRuntime) | Out-Null; " +
                 "$null=[Windows.Media.Ocr.OcrEngine,Windows.Foundation,ContentType=WindowsRuntime]; " +
                 "$null=[Windows.Graphics.Imaging.BitmapDecoder,Windows.Foundation,ContentType=WindowsRuntime]; " +
                 "$null=[Windows.Storage.StorageFile,Windows.Foundation,ContentType=WindowsRuntime]; " +
                 "$file=[Windows.Storage.StorageFile]::GetFileFromPathAsync('" + imagePath.Replace("'", "''") + "').GetAwaiter().GetResult(); " +
                 "$stream=$file.OpenAsync([Windows.Storage.FileAccessMode]::Read).GetAwaiter().GetResult(); " +
                 "$decoder=[Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream).GetAwaiter().GetResult(); " +
                 "$bmp=$decoder.GetSoftwareBitmapAsync().GetAwaiter().GetResult(); " +
                 "$engine=[Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages(); " +
                 "$result=$engine.RecognizeAsync($bmp).GetAwaiter().GetResult(); " +
                 "$text=($result.Lines | ForEach-Object { $_.Text }) -join [Environment]::NewLine; " +
                 "[Console]::OutputEncoding=[System.Text.Encoding]::UTF8; Write-Output $text";
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"" + ps.Replace("\"", "`\"") + "\"",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8
        };

        using var proc = Process.Start(psi);
        if (proc == null) return "";

        var stdout = proc.StandardOutput.ReadToEndAsync();
        var stderr = proc.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            await proc.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
        }

        string output = await stdout.ConfigureAwait(false);
        _ = await stderr.ConfigureAwait(false);
        return output;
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

