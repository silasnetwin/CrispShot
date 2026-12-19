// CrispShot - fast Windows screenshot tool
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text;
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

    // Older suite versions omitted "enabled"; treat missing as active.
    public bool Enabled { get; set; } = true;
}

internal enum DynamicPluginKind { PowerShell, Process, OpenUrl, CopyText }

internal sealed class DynamicPluginAction
{
    public DynamicPluginKind Kind { get; init; }
    public string Script { get; init; } = "";
    public string Command { get; init; } = "";
    public string Arguments { get; init; } = "";
    public string Url { get; init; } = "";
    public string Text { get; init; } = "";

    public string KindLabel => Kind switch
    {
        DynamicPluginKind.PowerShell => "PowerShell",
        DynamicPluginKind.Process => "Prozess",
        DynamicPluginKind.OpenUrl => "URL öffnen",
        DynamicPluginKind.CopyText => "Text kopieren",
        _ => "Plugin"
    };
}

internal sealed class DynamicPlugin
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Version { get; init; } = "";
    public string PluginDir { get; init; } = "";
    public DynamicPluginAction Action { get; init; } = new();
}

internal enum DynamicPluginResultKind { None, Image, Text, Opened, Error }

internal sealed record DynamicPluginResult(DynamicPluginResultKind Kind, string? Value = null, string? Message = null);

internal static partial class CrispShotPluginRuntime
{
    private static readonly string SuiteDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispSuite");
    private static readonly string ActivePath = Path.Combine(SuiteDir, "active-plugins.json");
    private static readonly string PluginsDir = Path.Combine(SuiteDir, "plugins");
    private static readonly string TempRoot = Path.Combine(Path.GetTempPath(), "CrispShot", "plugins");
    private static readonly object _gate = new();
    private static List<CrispShotPlugin> _plugins = new();
    private static List<DynamicPlugin> _dynamic = new();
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

        // Housekeeping only; no polling and no work while the app is idle.
        _ = Task.Run(CleanupTempFiles);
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
        List<CrispShotPlugin> enabled;
        try
        {
            if (!File.Exists(ActivePath))
            {
                lock (_gate) { _plugins = new(); _dynamic = new(); }
                ApplyFlags();
                return;
            }

            var json = File.ReadAllText(ActivePath);
            var list = JsonSerializer.Deserialize<List<CrispShotPlugin>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
            enabled = list
                .Where(p => string.Equals(p.TargetApp, "CrispShot", StringComparison.OrdinalIgnoreCase) && p.Enabled)
                .ToList();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Could not read {ActivePath}; no plugins are active.", ex);
            enabled = new();
        }

        var dynamicPlugins = BuildDynamicPlugins(enabled);
        lock (_gate) { _plugins = enabled; _dynamic = dynamicPlugins; }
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

    public static List<DynamicPlugin> DynamicPluginsSnapshot() { lock (_gate) return _dynamic.ToList(); }
}

