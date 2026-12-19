// CrispShot - fast Windows screenshot tool
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.IO;

namespace CrispShot;

public sealed partial class OverlayForm
{
    private Bitmap RenderResult()
    {
        Bitmap? result = null;
        var sel = GetSelectionBounds();
        if (sel.Width <= 0 || sel.Height <= 0) throw new InvalidOperationException("Keine Auswahl.");

        if (_mode == ClipMode.Freeform && _freeformPoints.Count > 2)
        {
            using var path = new GraphicsPath();
            path.AddLines(_freeformPoints.ToArray());
            path.CloseFigure();
            var bounds = Rectangle.Ceiling(path.GetBounds());
            bounds = Rectangle.Intersect(bounds, new Rectangle(0, 0, _screenshot.Width, _screenshot.Height));
            if (bounds.Width <= 0 || bounds.Height <= 0) throw new InvalidOperationException("Keine Auswahl.");
            result = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
            try
            {
                using (var g = Graphics.FromImage(result))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    var state = g.Save();
                    g.TranslateTransform(-bounds.Left, -bounds.Top);
                    g.SetClip(path);
                    g.DrawImageUnscaled(_screenshot, 0, 0);
                    foreach (var ann in _annotations)
                        ann.Draw(g, _screenshot, Point.Empty, false);
                    g.Restore(state);
                }
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }
        else
        {
            result = new Bitmap(sel.Width, sel.Height, PixelFormat.Format32bppArgb);
            try
            {
                using (var g = Graphics.FromImage(result))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.DrawImage(_screenshot, new Rectangle(0, 0, sel.Width, sel.Height), sel, GraphicsUnit.Pixel);
                    foreach (var ann in _annotations)
                        ann.Draw(g, _screenshot, new Point(sel.Left, sel.Top), false);
                }
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }
    }

    private async Task ConfirmSelectionAsync()
    {
        if (_copyBusy || !HasSelection()) return;
        _copyBusy = true;
        Bitmap? result = null;
        Bitmap? framed = null;
        try
        {
            result = RenderResult();
            var toCopy = result;
            string message;
            if (CrispShotPluginRuntime.StudioFrameEnabled)
            {
                framed = CrispShotPluginRuntime.ApplyStudioFrame(result);
                toCopy = framed;
                message = "Screenshot (Studio Frame) in Zwischenablage kopiert.";
            }
            else if (CrispShotPluginRuntime.MacFrameEnabled)
            {
                framed = CrispShotPluginRuntime.ApplyMacFrame(result);
                toCopy = framed;
                message = "Screenshot (macOS Frame) in Zwischenablage kopiert.";
            }
            else
            {
                message = "Screenshot in Zwischenablage kopiert.";
            }

            bool copied = await ClipboardService.SetImageAsync(toCopy).ConfigureAwait(true);
            if (!copied)
            {
                MessageBox.Show(this,
                    "Die Zwischenablage ist gerade von einer anderen Anwendung blockiert. Bitte erneut versuchen.",
                    "CrispShot", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _notify?.Invoke(message);
            CloseImmediately();
        }
        catch (Exception ex)
        {
            AppLog.Error("Copying the screenshot to the clipboard failed.", ex);
            if (!IsDisposed)
            {
                MessageBox.Show(this, "Kopieren fehlgeschlagen: " + ex.Message, "CrispShot", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        finally
        {
            framed?.Dispose();
            result?.Dispose();
            _copyBusy = false;
        }
    }

    private async Task RunQuickUploadAsync()
    {
        if (_uploadBusy || !HasSelection()) return;
        CloseTextInput();
        _uploadBusy = true;
        Invalidate();
        Bitmap? result = null;
        Bitmap? framed = null;
        try
        {
            var s = _settings.Upload ?? new UploadSettings();
            try { UploadService.Validate(s); }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    ex.Message + "\n\nBitte in den Einstellungen unter 'Upload konfigurieren...' ein Ziel hinterlegen.",
                    "CrispShot Upload", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            result = RenderResult();
            Bitmap toUpload = result;
            if (CrispShotPluginRuntime.StudioFrameEnabled)
            {
                framed = CrispShotPluginRuntime.ApplyStudioFrame(result);
                toUpload = framed;
            }
            else if (CrispShotPluginRuntime.MacFrameEnabled)
            {
                framed = CrispShotPluginRuntime.ApplyMacFrame(result);
                toUpload = framed;
            }

            // Encode off the UI thread so large 4K captures do not freeze the overlay.
            byte[] pngBytes = await Task.Run(() =>
            {
                using var ms = new MemoryStream();
                toUpload.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }).ConfigureAwait(true);
            string fileName = $"CrispShot_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.png";

            _notify?.Invoke("Upload läuft...");
            var upload = await UploadService.UploadPngAsync(s, pngBytes, fileName).ConfigureAwait(true);
            if (!upload.Success)
            {
                MessageBox.Show(this, "Upload fehlgeschlagen:\n" + (upload.Error ?? "Unbekannter Fehler"),
                    "CrispShot Upload", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            bool linkCopied = false;
            if (s.CopyLinkToClipboard && !string.IsNullOrWhiteSpace(upload.Url))
                linkCopied = await ClipboardService.SetTextAsync(upload.Url!).ConfigureAwait(true);

            _notify?.Invoke(linkCopied
                ? "Link kopiert: " + ShortUrl(upload.Url)
                : "Upload erfolgreich: " + ShortUrl(upload.Url));
            CloseImmediately();
        }
        catch (Exception ex)
        {
            AppLog.Error("Quick upload failed.", ex);
            if (!IsDisposed)
            {
                MessageBox.Show(this, "Upload fehlgeschlagen:\n" + ex.Message, "CrispShot Upload", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        finally
        {
            framed?.Dispose();
            result?.Dispose();
            _uploadBusy = false;
            if (!IsDisposed)
            {
                try { Invalidate(); } catch { /* best effort */ }
            }
        }
    }

    private static string ShortUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        url = url.Trim();
        return url.Length <= 72 ? url : url[..69] + "...";
    }

    private async Task RunOcrAsync()
    {
        if (_ocrBusy || !HasSelection()) return;
        CloseTextInput();
        _ocrBusy = true;
        Invalidate();
        Bitmap? result = null;
        try
        {
            result = RenderResult();

            var engine = CreateOcrEngine();
            if (engine == null)
            {
                _notify?.Invoke("OCR nicht verfügbar (keine Sprachdaten).");
                return;
            }

            string text = (await RecognizeTextAsync(engine, result)).Trim();

            // Small text is often missed by the Windows OCR engine: retry once, upscaled.
            if (string.IsNullOrWhiteSpace(text) && result.Width * 2 <= 4000 && result.Height * 2 <= 4000)
            {
                using var upscaled = new Bitmap(result.Width * 2, result.Height * 2);
                using (var g = Graphics.FromImage(upscaled))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(result, 0, 0, upscaled.Width, upscaled.Height);
                }
                text = (await RecognizeTextAsync(engine, upscaled)).Trim();
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                _notify?.Invoke("Kein Text im Screenshot erkannt.");
                return;
            }

            if (!await ClipboardService.SetTextAsync(text).ConfigureAwait(true))
            {
                MessageBox.Show(this, "Der erkannte Text konnte nicht in die Zwischenablage kopiert werden.",
                    "CrispShot", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _notify?.Invoke("Text aus Screenshot in Zwischenablage kopiert.");
            CloseImmediately();
        }
        catch (Exception ex)
        {
            AppLog.Error("OCR failed.", ex);
            if (!IsDisposed)
            {
                MessageBox.Show(this, "OCR fehlgeschlagen: " + ex.Message, "CrispShot", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        finally
        {
            result?.Dispose();
            _ocrBusy = false;
            if (!IsDisposed) Invalidate();
        }
    }

    private static Windows.Media.Ocr.OcrEngine? CreateOcrEngine()
    {
        var engine = Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine != null) return engine;

        foreach (var language in Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages)
        {
            engine = Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(language);
            if (engine != null) return engine;
        }

        foreach (string tag in new[] { "en-US", "de-DE" })
        {
            engine = Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language(tag));
            if (engine != null) return engine;
        }

        return null;
    }

    private static async Task<string> RecognizeTextAsync(Windows.Media.Ocr.OcrEngine engine, Bitmap bitmap)
    {
        using var softwareBitmap = CreateSoftwareBitmap(bitmap);
        var ocrResult = await engine.RecognizeAsync(softwareBitmap);
        return ocrResult?.Text ?? string.Empty;
    }

    private static Windows.Graphics.Imaging.SoftwareBitmap CreateSoftwareBitmap(Bitmap bitmap)
    {
        var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        BitmapData? data = null;
        try
        {
            data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            int size = Math.Abs(data.Stride) * data.Height;
            byte[] bytes = new byte[size];
            Marshal.Copy(data.Scan0, bytes, 0, size);

            int expectedStride = bitmap.Width * 4;
            byte[] pixels;

            if (data.Stride == expectedStride)
            {
                pixels = bytes;
            }
            else if (data.Stride > 0)
            {
                // Positive stride but padded - compact to contiguous rows.
                pixels = new byte[expectedStride * bitmap.Height];
                for (int y = 0; y < bitmap.Height; y++)
                {
                    Buffer.BlockCopy(bytes, y * data.Stride, pixels, y * expectedStride, expectedStride);
                }
            }
            else
            {
                // Rare bottom-up bitmap: flip to top-down contiguous rows.
                int srcStride = -data.Stride;
                pixels = new byte[expectedStride * bitmap.Height];
                for (int y = 0; y < bitmap.Height; y++)
                {
                    int srcRow = (bitmap.Height - 1 - y) * srcStride;
                    Buffer.BlockCopy(bytes, srcRow, pixels, y * expectedStride, expectedStride);
                }
            }

            var ibuffer = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(pixels);
            var softwareBitmap = Windows.Graphics.Imaging.SoftwareBitmap.CreateCopyFromBuffer(
                ibuffer,
                Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
                bitmap.Width,
                bitmap.Height,
                Windows.Graphics.Imaging.BitmapAlphaMode.Ignore);
            return softwareBitmap;
        }
        finally
        {
            if (data != null) bitmap.UnlockBits(data);
        }
    }

    private async Task SaveToFileAsync()
    {
        if (_saveBusy || !HasSelection()) return;
        _saveBusy = true;
        Bitmap? result = null;
        Bitmap? framed = null;
        try
        {
            result = RenderResult();
            Bitmap toSave = result;
            if (CrispShotPluginRuntime.StudioFrameEnabled)
            {
                framed = CrispShotPluginRuntime.ApplyStudioFrame(result);
                toSave = framed;
            }
            else if (CrispShotPluginRuntime.MacFrameEnabled)
            {
                framed = CrispShotPluginRuntime.ApplyMacFrame(result);
                toSave = framed;
            }

            string folder = _settings.ResolveSaveFolder();
            Directory.CreateDirectory(folder);

            string timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
            string path = Path.Combine(folder, $"Screenshot_{timestamp}.png");
            int i = 1;
            while (File.Exists(path))
            {
                path = Path.Combine(folder, $"Screenshot_{timestamp}_{i}.png");
                i++;
            }

            await Task.Run(() => toSave.Save(path, ImageFormat.Png)).ConfigureAwait(true);

            if (CrispShotPluginRuntime.MarkdownLinkEnabled)
            {
                CrispShotPluginRuntime.CopyMarkdownLink(path);
                _notify?.Invoke($"Gespeichert + Markdown-Link kopiert: {Path.GetFileName(path)}");
            }
            else
            {
                _notify?.Invoke($"Screenshot gespeichert: {Path.GetFileName(path)}");
            }
            CloseImmediately();
        }
        catch (Exception ex)
        {
            AppLog.Error("Saving the screenshot failed.", ex);
            if (!IsDisposed)
            {
                MessageBox.Show(this, "Speichern fehlgeschlagen: " + ex.Message, "CrispShot", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        finally
        {
            framed?.Dispose();
            result?.Dispose();
            _saveBusy = false;
        }
    }
}

