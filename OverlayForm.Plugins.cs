// CrispShot - fast Windows screenshot tool
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.IO;

namespace CrispShot;

public sealed partial class OverlayForm
{
    private static string DynamicPluginIcon(DynamicPlugin plugin)
    {
        var letters = new string(plugin.Name.Where(char.IsLetterOrDigit).ToArray());
        if (letters.Length >= 2) return letters[..2].ToUpperInvariant();
        if (letters.Length == 1) return letters.ToUpperInvariant();
        return "PL";
    }

    private static Color DynamicPluginColor(string id)
    {
        // Consistent CrispSuite plugin badge styling (high-contrast, readable).
        return Color.FromArgb(255, 29, 29, 31); // #1D1D1F
    }

    private sealed record PluginMenuEntry(string Id, string Label, Action Action);

    private sealed class PluginMenuColorTable : ProfessionalColorTable
    {
        private readonly bool _light;
        public PluginMenuColorTable(bool light) { _light = light; UseSystemColors = false; }

        public override Color MenuBorder => _light ? Color.FromArgb(229, 229, 234) : Color.FromArgb(42, 42, 47); // #E5E5EA / #2A2A2F
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => _light ? Color.FromArgb(242, 242, 247) : Color.FromArgb(52, 52, 58);
        public override Color MenuItemSelectedGradientBegin => MenuItemSelected;
        public override Color MenuItemSelectedGradientEnd => MenuItemSelected;
        public override Color MenuItemPressedGradientBegin => MenuItemSelected;
        public override Color MenuItemPressedGradientEnd => MenuItemSelected;
        public override Color ToolStripDropDownBackground => _light ? Color.FromArgb(255, 255, 255) : Color.FromArgb(22, 22, 24);
        public override Color ImageMarginGradientBegin => ToolStripDropDownBackground;
        public override Color ImageMarginGradientMiddle => ToolStripDropDownBackground;
        public override Color ImageMarginGradientEnd => ToolStripDropDownBackground;
        public override Color SeparatorDark => _light ? Color.FromArgb(229, 229, 234) : Color.FromArgb(58, 58, 62);
        public override Color SeparatorLight => SeparatorDark;
    }

    private static List<DynamicPlugin> DeduplicatePlugins(List<DynamicPlugin> plugins)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<DynamicPlugin>(plugins.Count);
        foreach (var p in plugins)
        {
            var key = (p.Id ?? p.Name ?? string.Empty).Trim();
            if (key.Length == 0) key = p.Name ?? string.Empty;
            if (seen.Add(key)) list.Add(p);
        }
        return list;
    }

    private List<PluginMenuEntry> BuildPluginMenuEntries(List<DynamicPlugin> dynamicPlugins)
    {
        var entries = new List<PluginMenuEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dynIds = new HashSet<string>(dynamicPlugins.Select(p => p.Id ?? string.Empty), StringComparer.OrdinalIgnoreCase);

        void Add(string id, string label, Action action)
        {
            if (seen.Add(id)) entries.Add(new PluginMenuEntry(id, label, action));
        }

        // Built-in plugin actions (only when no equivalent dynamic marketplace plugin is active)
        bool hasDynMac = dynIds.Contains("crispshot-macos-frame");
        bool hasDynStudio = dynIds.Contains("crispshot-studio-frame-blur");
        bool hasDynMarkdown = dynIds.Contains("crispshot-markdown-link");
        bool hasDynQr = dynIds.Contains("crispshot-qr-text-extract");

        if (CrispShotPluginRuntime.MacFrameEnabled && !hasDynMac)
            Add("builtin:mac-frame", "macOS Fensterrahmen (umschalten)", () => { CrispShotPluginRuntime.MacFrameEnabled = !CrispShotPluginRuntime.MacFrameEnabled; Invalidate(); });
        if (CrispShotPluginRuntime.StudioFrameEnabled && !hasDynStudio)
            Add("builtin:studio-frame", "Studio Frame aktiv", () => { /* always on when plugin active */ });
        if (CrispShotPluginRuntime.MarkdownLinkEnabled && !hasDynMarkdown)
            Add("builtin:markdown-link", "Markdown-Link kopieren (beim Speichern)", () => { CrispShotPluginRuntime.MarkdownLinkEnabled = !CrispShotPluginRuntime.MarkdownLinkEnabled; Invalidate(); });
        if (CrispShotPluginRuntime.QuickUploadEnabled)
            Add("builtin:quick-upload", _uploadBusy ? "Schnell-Upload läuft..." : "Schnell-Upload & Link teilen", () => _ = RunQuickUploadAsync());
        if (CrispShotPluginRuntime.QrTextExtractEnabled && !hasDynQr)
            Add("builtin:ocr-text", "Text erkennen (OCR)", async () =>
            {
                if (!HasSelection()) return;
                try
                {
                    using var bmp = RenderResult();
                    var text = await CrispShotPluginRuntime.TryExtractTextAsync(bmp);
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        MessageBox.Show(this, "Kein Text erkannt.", "CrispShot", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    try { Clipboard.SetText(text); } catch { }
                    MessageBox.Show(this, $"Text kopiert:\n\n{text}", "CrispShot", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Texterkennung fehlgeschlagen: " + ex.Message, "CrispShot", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            });

        foreach (var plugin in DeduplicatePlugins(dynamicPlugins))
        {
            var target = plugin;
            var name = string.IsNullOrWhiteSpace(plugin.Name) ? (plugin.Id ?? "Plugin") : plugin.Name;
            Add("dyn:" + (plugin.Id ?? name), name, () => _ = RunDynamicPluginAsync(target));
        }

        return entries;
    }

    private void ShowPluginMenu(List<PluginMenuEntry> entries)
    {
        if (entries.Count == 0) return;

        var light = _ui.Kind == EffectiveTheme.Light;
        var menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            ShowCheckMargin = false,
            Padding = new Padding(4),
            BackColor = light ? Color.FromArgb(255, 255, 255) : Color.FromArgb(255, 22, 22, 24),
            ForeColor = light ? Color.FromArgb(28, 28, 30) : Color.FromArgb(245, 245, 247),
            Renderer = new ToolStripProfessionalRenderer(new PluginMenuColorTable(light))
        };
        foreach (var entry in entries)
        {
            var item = new ToolStripMenuItem(entry.Label.Replace("&", "&&"))
            {
                Enabled = !_pluginBusy,
                ForeColor = light ? Color.FromArgb(28, 28, 30) : Color.FromArgb(245, 245, 247),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Regular),
                Padding = new Padding(6, 2, 6, 2)
            };
            var action = entry.Action;
            item.Click += (_, _) =>
            {
                // Defer so the ContextMenuStrip can finish its click/close lifecycle before plugin work
                // (which may dispose/close the overlay) runs.
                if (IsDisposed || Disposing) return;
                BeginInvoke(new Action(() =>
                {
                    if (IsDisposed || Disposing) return;
                    try { action(); } catch (Exception ex) { _notify?.Invoke("Plugin-Fehler: " + ex.Message); }
                }));
            };
            menu.Items.Add(item);
        }

        menu.Closed += (_, _) =>
        {
            // Dispose must not run synchronously inside WinForms' internal click/close handling.
            try
            {
                BeginInvoke(new Action(() =>
                {
                    try { if (!menu.IsDisposed) menu.Dispose(); } catch { }
                }));
            }
            catch
            {
                try { if (!menu.IsDisposed) menu.Dispose(); } catch { }
            }
        };
        var location = PointToClient(Cursor.Position);
        BeginInvoke(new Action(() =>
        {
            try
            {
                if (!IsDisposed && !Disposing) menu.Show(this, location);
                else if (!menu.IsDisposed) menu.Dispose();
            }
            catch
            {
                try { if (!menu.IsDisposed) menu.Dispose(); } catch { }
            }
        }));
    }

    private async Task RunDynamicPluginAsync(DynamicPlugin plugin)
    {
        if (_pluginBusy || !HasSelection()) return;

        if (!EnsurePluginTrust(plugin)) return;

        CloseTextInput();
        _pluginBusy = true;
        Invalidate();

        Bitmap? result = null;
        try
        {
            result = RenderResult();
            var pluginResult = await CrispShotPluginRuntime.RunDynamicPluginAsync(plugin, result).ConfigureAwait(true);

            if (IsDisposed || Disposing) return;

            switch (pluginResult.Kind)
            {
                case DynamicPluginResultKind.Image:
                    if (!string.IsNullOrWhiteSpace(pluginResult.Value))
                    {
                        LoadImageIntoEditor(pluginResult.Value);
                        _notify?.Invoke($"Plugin '{plugin.Name}': bearbeitetes Bild geladen.");
                    }
                    break;
                case DynamicPluginResultKind.Text:
                    if (!string.IsNullOrWhiteSpace(pluginResult.Value))
                    {
                        TryCopyText(pluginResult.Value);
                        _notify?.Invoke($"Plugin '{plugin.Name}': Text in die Zwischenablage kopiert.");
                    }
                    break;
                case DynamicPluginResultKind.Opened:
                    _notify?.Invoke($"Plugin '{plugin.Name}': geöffnet.");
                    break;
                case DynamicPluginResultKind.Error:
                    MessageBox.Show(this, pluginResult.Message ?? "Plugin-Fehler.", "CrispShot Plugin",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    break;
                default:
                    if (!string.IsNullOrWhiteSpace(pluginResult.Message))
                        _notify?.Invoke(pluginResult.Message);
                    break;
            }
        }
        catch (Exception ex)
        {
            try
            {
                MessageBox.Show(this, "Plugin fehlgeschlagen:\n" + ex.Message, "CrispShot Plugin",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { }
        }
        finally
        {
            result?.Dispose();
            _pluginBusy = false;
            if (!IsDisposed) Invalidate();
        }
    }

    /// <summary>
    /// Dynamic plugins can run PowerShell, start processes or open URLs. The user
    /// must approve each plugin version once; the approval is tied to a hash of
    /// the action and referenced files, so changed plugins are shown again.
    /// </summary>
    private bool EnsurePluginTrust(DynamicPlugin plugin)
    {
        if (PluginTrust.IsTrusted(_settings, plugin)) return true;

        string detail = plugin.Action.Kind switch
        {
            DynamicPluginKind.PowerShell => "Skript: " + plugin.Action.Script,
            DynamicPluginKind.Process => "Befehl: " + plugin.Action.Command + " " + plugin.Action.Arguments,
            DynamicPluginKind.OpenUrl => "URL: " + plugin.Action.Url,
            DynamicPluginKind.CopyText => "Text: " + plugin.Action.Text,
            _ => ""
        };
        if (detail.Length > 400) detail = detail[..400] + "…";

        var choice = MessageBox.Show(this,
            $"Das Plugin \"{plugin.Name}\" möchte eine Aktion ausführen.\n\n" +
            $"Typ: {plugin.Action.KindLabel}\n" +
            (detail.Length > 0 ? detail + "\n" : "") +
            $"Quelle: {plugin.PluginDir}\n\n" +
            "Führe Plugins nur aus, wenn du ihrer Quelle vertraust. " +
            "Die Zustimmung wird für diese Plugin-Version gespeichert.",
            "Plugin ausführen?",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);

        if (choice != DialogResult.Yes) return false;

        PluginTrust.Trust(_settings, plugin);
        try { SettingsStore.Save(_settings); }
        catch (Exception ex) { AppLog.Warn("Could not persist plugin trust decision.", ex); }
        AppLog.Info($"Plugin '{plugin.Id}' was trusted by the user.");
        return true;
    }

    private void LoadImageIntoEditor(string path)
    {
        Bitmap loaded;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var source = new Bitmap(stream);
            loaded = new Bitmap(source);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Bild konnte nicht geladen werden: " + ex.Message, ex);
        }

        if (loaded.Width <= 0 || loaded.Height <= 0)
        {
            loaded.Dispose();
            throw new InvalidOperationException("Das Plugin-Bild ist leer.");
        }

        var oldScreenshot = _screenshot;
        var oldDarkened = _darkened;

        _screenshot = loaded;
        _darkened = CreateDarkened(loaded);

        oldDarkened?.Dispose();
        oldScreenshot?.Dispose();

        _annotations.Clear();
        _currentAnnotation = null;
        _freeformPoints.Clear();
        _hoverAnnotation = null;
        _draggingAnnotation = null;
        _editingAnnotationOriginal = null;
        _mode = ClipMode.Rectangular;
        _selection = new Rectangle(0, 0, loaded.Width, loaded.Height);
        _hasSelectionFinalized = true;
        _editMode = true;

        Invalidate();
    }

    private static void TryCopyText(string text) => ClipboardService.TrySetText(text);
}

