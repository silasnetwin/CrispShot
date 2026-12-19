// CrispShot - fast Windows screenshot tool
using System.Runtime.InteropServices;

namespace CrispShot;

/// <summary>
/// Clipboard access with asynchronous retries. The Windows clipboard can be
/// briefly locked by other applications (CLIPBRD_E_CANT_OPEN). The old code
/// pumped messages with Application.DoEvents() and Thread.Sleep(), which froze
/// the overlay; this version waits without blocking the UI thread.
/// </summary>
internal static class ClipboardService
{
    private static readonly int[] DelaysMs = [20, 30, 40, 50, 60, 70, 80, 90, 100, 100, 100, 100];

    public static async Task<bool> SetTextAsync(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;

        for (int attempt = 0; attempt < DelaysMs.Length; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(text, copy: true);
                return true;
            }
            catch (ExternalException ex)
            {
                AppLog.Warn($"Clipboard text copy failed (attempt {attempt + 1}/{DelaysMs.Length}).", ex);
                await Task.Delay(DelaysMs[attempt]).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                AppLog.Error("Unexpected clipboard text error.", ex);
                return false;
            }
        }

        // Fallback: plain text through the legacy API.
        for (int attempt = 0; attempt < DelaysMs.Length; attempt++)
        {
            try
            {
                Clipboard.Clear();
                Clipboard.SetText(text);
                return true;
            }
            catch (ExternalException ex)
            {
                AppLog.Warn($"Clipboard text fallback failed (attempt {attempt + 1}/{DelaysMs.Length}).", ex);
                await Task.Delay(DelaysMs[attempt]).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                AppLog.Error("Unexpected clipboard text fallback error.", ex);
                return false;
            }
        }

        return false;
    }

    public static async Task<bool> SetImageAsync(Bitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);

        for (int attempt = 0; attempt < DelaysMs.Length; attempt++)
        {
            try
            {
                SetImageDataObject(bitmap);
                return true;
            }
            catch (ExternalException ex)
            {
                AppLog.Warn($"Clipboard image copy failed (attempt {attempt + 1}/{DelaysMs.Length}).", ex);
                await Task.Delay(DelaysMs[attempt]).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                AppLog.Error("Unexpected clipboard image error.", ex);
                return false;
            }
        }

        // Fallback: direct SetImage if the DataObject path keeps failing.
        for (int attempt = 0; attempt < DelaysMs.Length; attempt++)
        {
            try
            {
                Clipboard.Clear();
                Clipboard.SetImage(bitmap);
                return true;
            }
            catch (ExternalException ex)
            {
                AppLog.Warn($"Clipboard image fallback failed (attempt {attempt + 1}/{DelaysMs.Length}).", ex);
                await Task.Delay(DelaysMs[attempt]).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                AppLog.Error("Unexpected clipboard image fallback error.", ex);
                return false;
            }
        }

        return false;
    }

    /// <summary>Fire-and-forget text copy for non-critical notifications.</summary>
    public static void TrySetText(string text)
    {
        try
        {
            Clipboard.SetDataObject(text, copy: true);
        }
        catch (Exception ex)
        {
            AppLog.Warn("Clipboard text copy (best effort) failed.", ex);
            try { Clipboard.SetText(text); } catch { /* best effort */ }
        }
    }

    private static void SetImageDataObject(Bitmap bitmap)
    {
        var data = new DataObject();
        data.SetImage(bitmap);

        // PNG for apps that prefer it (preserves transparency for freeform captures).
        using var pngEncodeStream = new MemoryStream();
        bitmap.Save(pngEncodeStream, System.Drawing.Imaging.ImageFormat.Png);
        byte[] pngBytes = pngEncodeStream.ToArray();
        using var pngStream = new MemoryStream(pngBytes, writable: false);
        data.SetData("PNG", false, pngStream);

        // copy: true flushes via OleFlushClipboard, so the data survives after
        // the overlay closes and disposes its bitmaps.
        Clipboard.SetDataObject(data, copy: true);
    }
}

