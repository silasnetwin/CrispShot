// CrispShot - fast Windows screenshot tool
using System.Runtime;
using System.Runtime.InteropServices;

namespace CrispShot;

internal static class Program
{
    private static System.Threading.Mutex? _singleInstanceMutex;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSizeEx(IntPtr proc, IntPtr min, IntPtr max, uint flags);

    internal static void TrimMemoryNow()
    {
        try
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            try { SetProcessWorkingSetSizeEx(System.Diagnostics.Process.GetCurrentProcess().Handle, (IntPtr)(-1), (IntPtr)(-1), 0); } catch { }
        }
        catch { }
    }

    internal static void TrimMemorySoon(int delayMs = 200)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delayMs).ConfigureAwait(false);
                TrimMemoryNow();
            }
            catch { }
        });
    }

    internal static void ApplyNativeMenuTheme(ThemeMode mode)
    {
        // Stores the effective app theme so the native tray popup menu follows the
        // app setting (Light/Dark/System) instead of the OS theme, and applies it now.
        NativeTrayMenu.SetThemeMode(mode.ToString());
    }

    internal static void ApplyTheme(ThemeMode mode)
    {
        try
        {
            var effective = ThemeResolver.Resolve(mode);
            Application.SetColorMode(effective == EffectiveTheme.Dark ? SystemColorMode.Dark : SystemColorMode.Classic);
        }
        catch { }

        ApplyNativeMenuTheme(mode);
    }

    [STAThread]
    static void Main()
    {
        bool createdNew = false;
        _singleInstanceMutex = new System.Threading.Mutex(initiallyOwned: true, name: @"Local\CrispShot.SingleInstance", createdNew: out createdNew);
        if (!createdNew)
        {
            MessageBox.Show("CrispShot läuft bereits im System-Tray.", "CrispShot", MessageBoxButtons.OK, MessageBoxIcon.Information);
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            return;
        }

        try
        {
            TryEnablePerMonitorDpiAwareness();
            ApplicationConfiguration.Initialize();

            // Log unexpected UI and background crashes instead of exiting silently.
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, e) => AppLog.Error("Unhandled UI thread exception.", e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                AppLog.Error("Unhandled application exception.", e.ExceptionObject as Exception);

            AppLog.Info($"CrispShot {UpdateManager.CurrentDisplayVersion()} started " +
                $"(Windows {Environment.OSVersion.Version}, .NET {Environment.Version}, x64={Environment.Is64BitProcess}).");

            // Theme is applied after settings load in TrayApplicationContext, but set a sane default early.
            ApplyTheme(ThemeMode.System);
            CrispShotPluginRuntime.Start();
            Application.Run(new TrayApplicationContext());
        }
        finally
        {
            AppLog.Info("CrispShot is shutting down.");
            try { CrispShotPluginRuntime.Stop(); } catch { }
            try { _singleInstanceMutex.ReleaseMutex(); } catch { }
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
        }
    }

    private static void TryEnablePerMonitorDpiAwareness()
    {
        try
        {
            // PerMonitorV2 (-4). Do this before any window/WinForms init to avoid scaled-coordinate mismatches.
            var pmv2 = new IntPtr(-4);
            if (SetProcessDpiAwarenessContext(pmv2)) return;
        }
        catch { }

        try { Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); } catch { }
    }

    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);
}

internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly NotifyIcon _tray;
    private readonly HotkeyManager _hotkeys;
    private AppSettings _settings;
    private OverlayForm? _overlay;
    private readonly SynchronizationContext? _ui;
    private readonly Icon _appIcon;
    private readonly MenuOwnerWindow _menuOwner;
    private volatile bool _updateCheckInProgress;

    public TrayApplicationContext()
    {
        _ui = SynchronizationContext.Current;
        _settings = SettingsStore.Load();
        _hotkeys = new HotkeyManager();
        _hotkeys.HotkeyPressed += (_, _) => StartCapture();
        _appIcon = LoadTrayIcon();

        Program.ApplyTheme(_settings.ThemeMode);

        _menuOwner = new MenuOwnerWindow();

        _tray = new NotifyIcon
        {
            Icon = _appIcon,
            Text = "CrispShot",
            Visible = true
        };
        _tray.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Right)
                ShowNativeMenu();
        };
        _tray.DoubleClick += (_, _) => StartCapture();
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) StartCapture(); };

        // Apply autostart setting on startup (best effort, keeps registry in sync with setting).
        try { AutoStartManager.Apply(_settings.AutoStart); } catch { /* best effort */ }

        // Register default/saved hotkey on startup
        if (!_hotkeys.Register(_settings.Hotkey, out var error))
        {
            _tray.ShowBalloonTip(5000, "CrispShot - Hotkey nicht verfügbar",
                error + "\n\nDie App läuft weiter im Tray. Über \"Einstellungen...\" können Sie eine andere Kombination wählen.",
                ToolTipIcon.Warning);
            MessageBox.Show(error + "\n\nDie App läuft weiter im System-Tray. Sie können über das Tray-Menü eine andere Kombination festlegen.",
                "CrispShot - Hotkey nicht verfügbar", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        else
        {
            _tray.ShowBalloonTip(2500, "CrispShot",
                $"Bereit. Hotkey: {_settings.Hotkey.DisplayString()} (per Tray änderbar).",
                ToolTipIcon.Info);
        }

        _ = Task.Run(async () =>
        {
            try { await Task.Delay(600).ConfigureAwait(false); Program.TrimMemoryNow(); } catch { }
        });

        if (_settings.AutoUpdate)
            _ = CheckForUpdatesAsync(userInitiated: false);
    }

    private void ShowNativeMenu()
    {
        const uint CMD_CAPTURE = 1;
        const uint CMD_FOLDER = 2;
        const uint CMD_SETTINGS = 3;
        const uint CMD_UPDATE = 4;
        const uint CMD_UNINSTALL = 5;
        const uint CMD_EXIT = 6;
        const uint CMD_MAC_FRAME = 7;
        const uint CMD_MARKDOWN = 8;
        const uint CMD_LOGS = 9;

        CrispShotPluginRuntime.Reload();
        string hotkey = $"\t{_settings.Hotkey.DisplayString()}";
        var macLabel = (CrispShotPluginRuntime.MacFrameEnabled ? "✓ " : "") + "macOS Frame (Plugin)";
        var mdLabel = (CrispShotPluginRuntime.MarkdownLinkEnabled ? "✓ " : "") + "Markdown-Link Export (Plugin)";
        var selected = NativeTrayMenu.Show(_menuOwner.Handle,
            new NativeTrayMenu.MenuItem(CMD_CAPTURE, $"Screenshot aufnehmen{hotkey}"),
            new NativeTrayMenu.MenuItem(CMD_FOLDER, "Screenshot-Ordner öffnen"),
            new NativeTrayMenu.MenuItem(0, string.Empty, Separator: true),
            new NativeTrayMenu.MenuItem(CMD_MAC_FRAME, macLabel),
            new NativeTrayMenu.MenuItem(CMD_MARKDOWN, mdLabel),
            new NativeTrayMenu.MenuItem(0, string.Empty, Separator: true),
            new NativeTrayMenu.MenuItem(CMD_SETTINGS, "Einstellungen..."),
            new NativeTrayMenu.MenuItem(CMD_UPDATE, "Nach Updates suchen..."),
            new NativeTrayMenu.MenuItem(CMD_LOGS, "Logordner öffnen"),
            new NativeTrayMenu.MenuItem(0, string.Empty, Separator: true),
            new NativeTrayMenu.MenuItem(CMD_UNINSTALL, "CrispShot deinstallieren..."),
            new NativeTrayMenu.MenuItem(0, string.Empty, Separator: true),
            new NativeTrayMenu.MenuItem(CMD_EXIT, "Beenden"));

        switch (selected)
        {
            case CMD_CAPTURE: StartCapture(); break;
            case CMD_FOLDER: OpenSaveFolder(); break;
            case CMD_MAC_FRAME:
                CrispShotPluginRuntime.MacFrameEnabled = !CrispShotPluginRuntime.MacFrameEnabled;
                _tray.ShowBalloonTip(1500, "CrispShot", CrispShotPluginRuntime.MacFrameEnabled ? "macOS Frame aktiviert (für diese Sitzung)." : "macOS Frame deaktiviert.", ToolTipIcon.Info);
                break;
            case CMD_MARKDOWN:
                CrispShotPluginRuntime.MarkdownLinkEnabled = !CrispShotPluginRuntime.MarkdownLinkEnabled;
                _tray.ShowBalloonTip(1500, "CrispShot", CrispShotPluginRuntime.MarkdownLinkEnabled ? "Markdown-Link Export aktiviert." : "Markdown-Link Export deaktiviert.", ToolTipIcon.Info);
                break;
            case CMD_SETTINGS: ShowSettings(); break;
            case CMD_UPDATE: _ = CheckForUpdatesAsync(userInitiated: true); break;
            case CMD_LOGS: AppLog.OpenLogFolder(); break;
            case CMD_UNINSTALL: UninstallApp(); break;
            case CMD_EXIT: ExitApp(); break;
        }

        if (_overlay == null || _overlay.IsDisposed)
            Program.TrimMemorySoon();
    }

    private static Icon LoadTrayIcon()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
            {
                using var icon = Icon.ExtractAssociatedIcon(exe);
                if (icon != null)
                    return new Icon(icon, SystemInformation.SmallIconSize);
            }
        }
        catch { }
        return AppIconFactory.Create();
    }

    private void StartCapture()
    {
        if (_ui != null && SynchronizationContext.Current != _ui)
        {
            _ui.Post(_ => StartCapture(), null);
            return;
        }

        if (_overlay != null && !_overlay.IsDisposed)
        {
            _overlay.ForceToForeground();
            return;
        }

        Bitmap? screenshot = null;
        try
        {
            // Capture the screen immediately, before showing the overlay, while the active
            // fullscreen/borderless window is still visible and unchanged.
            screenshot = OverlayForm.CaptureVirtualScreen(out var bounds);

            _overlay = new OverlayForm(screenshot, bounds, _settings, ShowNotification, _appIcon);
            screenshot = null; // ownership transferred to overlay
            _overlay.FormClosed += (_, _) =>
            {
                _overlay = null;
                Program.TrimMemorySoon();
            };
            _overlay.Show();
            _overlay.ForceToForeground();
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not start the capture overlay.", ex);
            screenshot?.Dispose();
            _overlay = null;
            MessageBox.Show("Screenshot-Overlay konnte nicht gestartet werden:\n" + ex.Message,
                "CrispShot", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ShowSettings()
    {
        try
        {
            using var dlg = new HotkeySettingsForm(_settings);
            var result = dlg.ShowDialog();

            if (dlg.RequestedAction == SettingsRequest.CheckUpdates)
            {
                _ = CheckForUpdatesAsync(userInitiated: true);
                return;
            }
            if (dlg.RequestedAction == SettingsRequest.Uninstall)
            {
                UninstallApp();
                return;
            }

            if (result != DialogResult.OK) return;

            var next = dlg.UpdatedSettings;
            if (!_hotkeys.Register(next.Hotkey, out var error))
            {
                MessageBox.Show(error, "Hotkey konnte nicht registriert werden", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                if (!_hotkeys.IsRegistered)
                {
                    if (!_hotkeys.Register(_settings.Hotkey, out _))
                    {
                        _tray.ShowBalloonTip(4000, "CrispShot", "Kein Hotkey aktiv. Bitte über das Tray-Menü einen neuen Hotkey festlegen.", ToolTipIcon.Warning);
                    }
                }
                return;
            }

            try
            {
                AutoStartManager.Apply(next.AutoStart);
            }
            catch (Exception ex)
            {
                AppLog.Warn("Autostart could not be updated.", ex);
                MessageBox.Show("Autostart konnte nicht aktualisiert werden:\n" + ex.Message,
                    "CrispShot", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            _settings = next;
            Program.ApplyTheme(_settings.ThemeMode);
            try
            {
                SettingsStore.Save(_settings);
            }
            catch (Exception ex)
            {
                AppLog.Error("Settings could not be saved.", ex);
                MessageBox.Show("Einstellungen wurden angewendet, konnten aber nicht gespeichert werden:\n" + ex.Message,
                    "CrispShot", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            _tray.ShowBalloonTip(2000, "CrispShot", $"Einstellungen gespeichert. Hotkey: {_settings.Hotkey.DisplayString()}", ToolTipIcon.Info);
        }
        finally
        {
            Program.TrimMemorySoon();
        }
    }
    private void ShowNotification(string message)
    {
        if (_ui != null && SynchronizationContext.Current != _ui)
        {
            _ui.Post(_ => ShowNotification(message), null);
            return;
        }

        try
        {
            _tray.ShowBalloonTip(2200, "CrispShot", message, ToolTipIcon.Info);
        }
        catch { /* non-critical */ }
    }

    private void OpenSaveFolder()
    {
        try
        {
            string folder = _settings.ResolveSaveFolder();
            Directory.CreateDirectory(folder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = folder,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show("Ordner konnte nicht geöffnet werden:\n" + ex.Message,
                "CrispShot", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task CheckForUpdatesAsync(bool userInitiated)
    {
        if (_updateCheckInProgress)
        {
            if (userInitiated)
                ShowMessage("CrispShot", "Es wird bereits nach Updates gesucht.", MessageBoxIcon.Information);
            return;
        }

        _updateCheckInProgress = true;
        try
        {
            using var checkCts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var result = await UpdateManager.CheckForUpdateAsync(checkCts.Token).ConfigureAwait(false);

            if (result.Status == UpdateManager.UpdateCheckStatus.NewerThanLatest)
            {
                if (userInitiated)
                    ShowMessage("CrispShot", $"Sie nutzen eine neuere Version (v{UpdateManager.CurrentDisplayVersion()}) als das aktuellste Release ({result.LatestTag}).", MessageBoxIcon.Information);
                return;
            }

            if (result.Status == UpdateManager.UpdateCheckStatus.UpToDate || result.Update is null)
            {
                if (userInitiated)
                    ShowMessage("CrispShot", $"Sie nutzen bereits die neueste Version (v{UpdateManager.CurrentDisplayVersion()}).", MessageBoxIcon.Information);
                return;
            }

            var update = result.Update;
            var prompt = $"Eine neue CrispShot-Version ist verfügbar: {update.Tag} (aktuell: v{UpdateManager.CurrentDisplayVersion()}).\n\n" +
                         "Jetzt herunterladen und installieren?\n\n" +
                         "Ja = Update jetzt installieren\nNein = Release-Seite öffnen\nAbbrechen = Später";

            DialogResult choice = ShowPrompt(prompt, "Update verfügbar", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Information);
            if (choice == DialogResult.Cancel) return;

            if (choice == DialogResult.No)
            {
                UpdateManager.OpenReleasesPage();
                return;
            }

            ShowNotification($"Update {update.Tag} wird heruntergeladen...");
            // The download gets its own generous budget; the 25s check token must not
            // expire while the user is reading the confirmation dialogs.
            using var downloadCts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            string downloaded = await UpdateManager.DownloadUpdateAsync(update, downloadCts.Token).ConfigureAwait(false);

            DialogResult apply = ShowPrompt(
                $"Update {update.Tag} wurde heruntergeladen.\n\nCrispShot jetzt neu starten und das Update installieren?",
                "Update bereit",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (apply != DialogResult.Yes)
            {
                ShowMessage("CrispShot", "Update wurde heruntergeladen, aber noch nicht installiert. Sie können es später erneut über das Tray-Menü installieren.", MessageBoxIcon.Information);
                return;
            }

            UpdateManager.ApplyUpdateAndRestart(downloaded);
            RunOnUi(() => ExitApp());
        }
        catch (Exception ex)
        {
            AppLog.Error("Update check or installation failed.", ex);
            if (userInitiated)
                ShowMessage("CrispShot - Update fehlgeschlagen", "Update konnte nicht geprüft/installiert werden:\n" + ex.Message, MessageBoxIcon.Warning);
        }
        finally
        {
            _updateCheckInProgress = false;
        }
    }

    private DialogResult ShowPrompt(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
    {
        if (_ui != null && SynchronizationContext.Current != _ui)
        {
            DialogResult result = DialogResult.Cancel;
            using var done = new ManualResetEventSlim(false);
            _ui.Post(_ =>
            {
                try { result = MessageBox.Show(text, caption, buttons, icon); }
                finally { done.Set(); }
            }, null);
            done.Wait();
            return result;
        }

        return MessageBox.Show(text, caption, buttons, icon);
    }

    private void ShowMessage(string caption, string text, MessageBoxIcon icon)
    {
        _ = ShowPrompt(text, caption, MessageBoxButtons.OK, icon);
    }

    private void RunOnUi(Action action)
    {
        if (_ui != null && SynchronizationContext.Current != _ui)
        {
            _ui.Post(_ => action(), null);
            return;
        }
        action();
    }

    private void UninstallApp()
    {
        var confirm = MessageBox.Show(
            "Möchten Sie CrispShot von diesem PC entfernen?\n\n" +
            "Dabei wird der Autostart-Eintrag (falls aktiv) entfernt. " +
            "Die Programmdatei (CrispShot.exe) muss anschließend manuell gelöscht werden.",
            "CrispShot deinstallieren",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);

        if (confirm != DialogResult.Yes)
            return;

        var removeData = MessageBox.Show(
            "Sollen auch alle App-Daten von CrispShot automatisch gelöscht werden?\n\n" +
            $"Dazu gehören die Einstellungen unter:\n{SettingsStore.DataDirectory}\n\n" +
            "Hinweis: Ihre gespeicherten Screenshots im Screenshot-Ordner werden nicht gelöscht.",
            "App-Daten ebenfalls löschen?",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);

        // Remove autostart always when uninstalling.
        try { AutoStartManager.Apply(false); } catch { /* best effort */ }

        string dataNote;
        if (removeData == DialogResult.Yes)
        {
            try
            {
                SettingsStore.DeleteAllData();
                dataNote = "App-Daten wurden gelöscht.";
            }
            catch (Exception ex)
            {
                dataNote = "App-Daten konnten nicht vollständig gelöscht werden:\n" + ex.Message;
            }
        }
        else
        {
            dataNote = "App-Daten wurden behalten.";
        }

        MessageBox.Show(
            "CrispShot wurde deaktiviert.\n\n" +
            $"- Autostart-Eintrag entfernt.\n- {dataNote}\n\n" +
            "Sie können die CrispShot.exe jetzt manuell löschen (z. B. im Downloads- oder Programmordner).",
            "Deinstallation abgeschlossen",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);

        ExitApp();
    }

    private void ExitApp()
    {
        try { CrispShotPluginRuntime.Stop(); } catch { }
        try { _hotkeys.Dispose(); } catch { }
        try { _tray.Visible = false; _tray.Dispose(); } catch { }
        try { _appIcon.Dispose(); } catch { }
        try { _menuOwner.Destroy(); } catch { }
        try { if (_overlay != null && !_overlay.IsDisposed) _overlay.Close(); } catch { }
        _overlay = null;
        ExitThread();
    }
}


internal sealed class MenuOwnerWindow : NativeWindow, IDisposable
{
    public MenuOwnerWindow()
    {
        CreateHandle(new CreateParams());
    }

    public void Destroy()
    {
        if (Handle != IntPtr.Zero)
            DestroyHandle();
    }

    public void Dispose() => Destroy();
}internal static class AppIconFactory
{
    public static Icon Create()
    {
        // Multi-size icon via a simple 32x32 bitmap (sharp enough for tray; WinForms scales).
        // Also used as form icon.
        using var bmp = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            // Dark rounded square background
            using var bgBrush = new SolidBrush(Color.FromArgb(32, 32, 36));
            FillRoundRect(g, bgBrush, new Rectangle(1, 1, 30, 30), 8);

            // Accent border
            using var borderPen = new Pen(Color.FromArgb(90, 170, 255), 1.6f);
            DrawRoundRect(g, borderPen, new Rectangle(2, 2, 27, 27), 7);

            // Selection corners (snipping marks)
            using var markPen = new Pen(Color.White, 1.8f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
            // top-left
            g.DrawLine(markPen, 8, 12, 8, 8); g.DrawLine(markPen, 8, 8, 12, 8);
            // top-right
            g.DrawLine(markPen, 20, 8, 24, 8); g.DrawLine(markPen, 24, 8, 24, 12);
            // bottom-left
            g.DrawLine(markPen, 8, 20, 8, 24); g.DrawLine(markPen, 8, 24, 12, 24);
            // bottom-right
            g.DrawLine(markPen, 20, 24, 24, 24); g.DrawLine(markPen, 24, 24, 24, 20);

            // Small accent cut line
            using var accent = new Pen(Color.FromArgb(90, 170, 255), 1.5f);
            g.DrawLine(accent, 11, 16, 21, 16);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var tmp = Icon.FromHandle(hIcon);
            return (Icon)tmp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static void FillRoundRect(Graphics g, Brush brush, Rectangle r, int radius)
    {
        using var path = RoundRectPath(r, radius);
        g.FillPath(brush, path);
    }

    private static void DrawRoundRect(Graphics g, Pen pen, Rectangle r, int radius)
    {
        using var path = RoundRectPath(r, radius);
        g.DrawPath(pen, path);
    }

    private static System.Drawing.Drawing2D.GraphicsPath RoundRectPath(Rectangle r, int radius)
    {
        int d = radius * 2;
        var path = new System.Drawing.Drawing2D.GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}





