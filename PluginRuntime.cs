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

internal static class CrispShotPluginRuntime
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
        catch
        {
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

    private static readonly (string Key, DynamicPluginKind Kind)[] DynamicTypeKeys =
    [
        ("powershell", DynamicPluginKind.PowerShell),
        ("process", DynamicPluginKind.Process),
        ("openUrl", DynamicPluginKind.OpenUrl),
        ("copyText", DynamicPluginKind.CopyText)
    ];

    private static List<DynamicPlugin> BuildDynamicPlugins(IEnumerable<CrispShotPlugin> source)
    {
        var result = new List<DynamicPlugin>();
        foreach (var entry in source)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(entry.ScriptOrPayload)) continue;
                if (!TryParseAction(entry.ScriptOrPayload, out var action)) continue;

                string id = string.IsNullOrWhiteSpace(entry.Id) ? "plugin" : entry.Id.Trim();
                string dir = Path.Combine(PluginsDir, SanitizeSegment(id));
                result.Add(new DynamicPlugin
                {
                    Id = id,
                    Name = string.IsNullOrWhiteSpace(entry.Name) ? id : entry.Name.Trim(),
                    Version = entry.Version,
                    PluginDir = dir,
                    Action = action
                });
            }
            catch { }
        }
        return result;
    }

    private static bool TryParseAction(string json, out DynamicPluginAction action)
    {
        action = new DynamicPluginAction();

        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch { return false; }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;

            JsonElement? payload = null;
            if (TryGetProperty(root, "payload", out var payloadElement) && payloadElement.ValueKind == JsonValueKind.Object)
                payload = payloadElement;

            DynamicPluginKind kind = default;
            JsonElement? config = null;
            bool typedShape = false;

            foreach (var (key, mappedKind) in DynamicTypeKeys)
            {
                if (TryGetProperty(root, key, out var cfg) ||
                    (payload.HasValue && TryGetProperty(payload.Value, key, out cfg)))
                {
                    kind = mappedKind;
                    config = cfg;
                    typedShape = true;
                    break;
                }
            }

            if (!typedShape)
            {
                var type = ReadString(root, payload, "type", "action", "kind", "mode");
                if (type == null || !TryMapKind(type, out kind)) return false;

                if (TryGetProperty(root, "config", out var cfg) && cfg.ValueKind == JsonValueKind.Object)
                    config = cfg;
                else if (payload.HasValue && TryGetProperty(payload.Value, "config", out cfg) && cfg.ValueKind == JsonValueKind.Object)
                    config = cfg;
            }

            string primary = config.HasValue && config.Value.ValueKind == JsonValueKind.String
                ? config.Value.GetString() ?? ""
                : "";
            JsonElement? configObject = config.HasValue && config.Value.ValueKind == JsonValueKind.Object
                ? config.Value
                : null;

            string? ReadFromAll(params string[] names)
            {
                if (configObject.HasValue)
                    foreach (var name in names)
                        if (TryGetString(configObject.Value, name, out var value)) return value;

                foreach (var name in names)
                    if (TryGetString(root, name, out var value)) return value;

                if (payload.HasValue)
                    foreach (var name in names)
                        if (TryGetString(payload.Value, name, out var value)) return value;

                return null;
            }

            string script = ReadFromAll("script", "scriptFile", "file", "path") ?? "";
            string command = ReadFromAll("command", "exe", "program") ?? "";
            string url = ReadFromAll("url", "uri", "link") ?? "";
            string text = ReadFromAll("text", "clipboard", "value") ?? "";
            string args = ReadFromAll("args", "arguments", "parameters") ?? "";

            if (kind == DynamicPluginKind.PowerShell && string.IsNullOrWhiteSpace(script)) script = primary;
            if (kind == DynamicPluginKind.Process && string.IsNullOrWhiteSpace(command)) command = primary;
            if (kind == DynamicPluginKind.OpenUrl && string.IsNullOrWhiteSpace(url)) url = primary;
            if (kind == DynamicPluginKind.CopyText && string.IsNullOrWhiteSpace(text)) text = primary;

            action = new DynamicPluginAction
            {
                Kind = kind,
                Script = script.Trim(),
                Command = command.Trim(),
                Arguments = args,
                Url = url.Trim(),
                Text = text
            };
            return true;
        }
    }

    private static bool TryMapKind(string value, out DynamicPluginKind kind)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "powershell":
            case "ps1":
            case "script":
                kind = DynamicPluginKind.PowerShell;
                return true;
            case "process":
            case "cli":
            case "exec":
            case "tool":
                kind = DynamicPluginKind.Process;
                return true;
            case "openurl":
            case "url":
            case "open":
                kind = DynamicPluginKind.OpenUrl;
                return true;
            case "copytext":
            case "text":
            case "clipboard":
                kind = DynamicPluginKind.CopyText;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    private static string? ReadString(JsonElement root, JsonElement? payload, params string[] names)
    {
        foreach (var name in names)
            if (TryGetString(root, name, out var value)) return value;

        if (payload.HasValue)
            foreach (var name in names)
                if (TryGetString(payload.Value, name, out var value)) return value;

        return null;
    }

    private static bool TryGetString(JsonElement element, string name, out string value)
    {
        if (element.ValueKind == JsonValueKind.Object &&
            TryGetProperty(element, name, out var property) &&
            property.ValueKind == JsonValueKind.String)
        {
            value = property.GetString() ?? "";
            return true;
        }

        value = "";
        return false;
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    public static async Task<DynamicPluginResult> RunDynamicPluginAsync(DynamicPlugin plugin, Bitmap image)
    {
        string? imagePath = null;
        try
        {
            Directory.CreateDirectory(plugin.PluginDir);
            imagePath = SaveTempImage(image, plugin.Id);
            return plugin.Action.Kind switch
            {
                DynamicPluginKind.PowerShell => await RunPowerShellAsync(plugin, imagePath).ConfigureAwait(false),
                DynamicPluginKind.Process => await RunProcessActionAsync(plugin, imagePath).ConfigureAwait(false),
                DynamicPluginKind.OpenUrl => OpenUrlAction(plugin, imagePath),
                DynamicPluginKind.CopyText => CopyTextAction(plugin, imagePath),
                _ => new DynamicPluginResult(DynamicPluginResultKind.Error, Message: $"Plugin '{plugin.Name}': Unbekannter Aktionstyp.")
            };
        }
        catch (Exception ex)
        {
            return new DynamicPluginResult(DynamicPluginResultKind.Error, Message: $"Plugin '{plugin.Name}' fehlgeschlagen: {ex.Message}");
        }
    }

    private static async Task<DynamicPluginResult> RunPowerShellAsync(DynamicPlugin plugin, string imagePath)
    {
        string? scriptPath = ResolvePowerShellScript(plugin);
        if (scriptPath == null)
        {
            return new DynamicPluginResult(DynamicPluginResultKind.Error,
                Message: $"Plugin '{plugin.Name}': Das Skript muss eine .ps1-Datei in\n{plugin.PluginDir}\nsein.");
        }

        if (!File.Exists(scriptPath))
        {
            return new DynamicPluginResult(DynamicPluginResultKind.Error,
                Message: $"Plugin '{plugin.Name}': Skript nicht gefunden:\n{scriptPath}");
        }

        var psi = CreateProcessInfo("powershell.exe", plugin.PluginDir);
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-Command");

        string arguments = ExpandTokens(plugin.Action.Arguments, imagePath, plugin.PluginDir);
        var tokens = string.IsNullOrWhiteSpace(arguments)
            ? new List<string> { imagePath }
            : SplitArguments(arguments);

        // Run via -Command so redirected stdout is always UTF-8 (umlauts survive).
        var command = new StringBuilder("[Console]::OutputEncoding=[System.Text.Encoding]::UTF8; & '");
        command.Append(scriptPath.Replace("'", "''")).Append('\'');
        foreach (var token in tokens)
            command.Append(" '").Append(token.Replace("'", "''")).Append('\'');
        psi.ArgumentList.Add(command.ToString());

        var (exitCode, stdout, stderr) = await RunProcessAsync(psi, 60000).ConfigureAwait(false);
        return InterpretProcessOutput(plugin, exitCode, stdout, stderr);
    }

    private static async Task<DynamicPluginResult> RunProcessActionAsync(DynamicPlugin plugin, string imagePath)
    {
        string command = ExpandTokens(plugin.Action.Command, imagePath, plugin.PluginDir).Trim();
        if (string.IsNullOrWhiteSpace(command))
            command = plugin.Id + ".exe";

        if (!Path.IsPathRooted(command))
        {
            bool hasSeparator = command.Contains('/') || command.Contains('\\');
            string local = Path.Combine(plugin.PluginDir, command);
            if (hasSeparator || File.Exists(local)) command = local;
        }

        var psi = CreateProcessInfo(command, plugin.PluginDir);
        string arguments = ExpandTokens(plugin.Action.Arguments, imagePath, plugin.PluginDir);
        if (string.IsNullOrWhiteSpace(arguments))
            psi.ArgumentList.Add(imagePath);
        else
            psi.Arguments = arguments;

        var (exitCode, stdout, stderr) = await RunProcessAsync(psi, 120000).ConfigureAwait(false);
        return InterpretProcessOutput(plugin, exitCode, stdout, stderr);
    }

    private static DynamicPluginResult OpenUrlAction(DynamicPlugin plugin, string imagePath)
    {
        string url = ExpandTokens(plugin.Action.Url, imagePath, plugin.PluginDir).Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            return new DynamicPluginResult(DynamicPluginResultKind.Error,
                Message: $"Plugin '{plugin.Name}': Keine URL konfiguriert.");
        }

        Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        return new DynamicPluginResult(DynamicPluginResultKind.Opened, url);
    }

    private static DynamicPluginResult CopyTextAction(DynamicPlugin plugin, string imagePath)
    {
        string text = ExpandTokens(plugin.Action.Text, imagePath, plugin.PluginDir);
        if (string.IsNullOrWhiteSpace(text))
        {
            return new DynamicPluginResult(DynamicPluginResultKind.None,
                Message: $"Plugin '{plugin.Name}' hat keinen Text konfiguriert.");
        }

        return new DynamicPluginResult(DynamicPluginResultKind.Text, text);
    }

    private static string? ResolvePowerShellScript(DynamicPlugin plugin)
    {
        string script = string.IsNullOrWhiteSpace(plugin.Action.Script)
            ? plugin.Id + ".ps1"
            : plugin.Action.Script.Trim().Trim('"');

        try
        {
            string full = Path.IsPathRooted(script) ? script : Path.Combine(plugin.PluginDir, script);
            full = Path.GetFullPath(full);
            string dir = Path.GetFullPath(plugin.PluginDir);

            if (!full.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return null;
            if (!string.Equals(Path.GetExtension(full), ".ps1", StringComparison.OrdinalIgnoreCase))
                return null;

            return full;
        }
        catch
        {
            return null;
        }
    }

    private static ProcessStartInfo CreateProcessInfo(string fileName, string workingDirectory)
    {
        return new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunProcessAsync(ProcessStartInfo psi, int timeoutMs)
    {
        using var process = new Process { StartInfo = psi };
        if (!process.Start())
            throw new InvalidOperationException("Prozess konnte nicht gestartet werden.");

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();

        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"Zeitüberschreitung nach {timeoutMs / 1000} s.");
        }

        string stdout = await stdoutTask.ConfigureAwait(false);
        string stderr = await stderrTask.ConfigureAwait(false);
        return (process.ExitCode, stdout, stderr);
    }

    private static DynamicPluginResult InterpretProcessOutput(DynamicPlugin plugin, int exitCode, string stdout, string stderr)
    {
        string output = stdout.Trim();
        string error = stderr.Trim();

        string? returnedImage = TryFindImagePath(output, plugin.PluginDir);
        if (returnedImage != null)
            return new DynamicPluginResult(DynamicPluginResultKind.Image, returnedImage);

        if (exitCode != 0)
        {
            string detail = !string.IsNullOrWhiteSpace(error)
                ? error
                : !string.IsNullOrWhiteSpace(output)
                    ? output
                    : "Exit-Code " + exitCode + ".";
            return new DynamicPluginResult(DynamicPluginResultKind.Error,
                Message: $"Plugin '{plugin.Name}' fehlgeschlagen: {detail}");
        }

        if (!string.IsNullOrWhiteSpace(output))
            return new DynamicPluginResult(DynamicPluginResultKind.Text, output);

        return new DynamicPluginResult(DynamicPluginResultKind.None,
            Message: $"Plugin '{plugin.Name}' hat keine Ausgabe geliefert.");
    }

    private static string? TryFindImagePath(string output, string pluginDir)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;

        var lines = output.Split('\n');
        for (int i = lines.Length - 1; i >= 0; i--)
        {
            string line = lines[i].Trim().Trim('"', '\'').Trim();
            if (line.Length == 0) continue;

            if (line.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                try { line = new Uri(line).LocalPath; }
                catch { continue; }
            }

            try
            {
                string candidate = Path.IsPathRooted(line) ? line : Path.Combine(pluginDir, line);
                candidate = Path.GetFullPath(candidate);
                if (!File.Exists(candidate)) continue;

                string extension = Path.GetExtension(candidate);
                if (extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
                    extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                    extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                    extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase) ||
                    extension.Equals(".gif", StringComparison.OrdinalIgnoreCase) ||
                    extension.Equals(".webp", StringComparison.OrdinalIgnoreCase) ||
                    extension.Equals(".tif", StringComparison.OrdinalIgnoreCase) ||
                    extension.Equals(".tiff", StringComparison.OrdinalIgnoreCase))
                {
                    return candidate;
                }
            }
            catch { }
        }

        return null;
    }

    private static string ExpandTokens(string template, string? imagePath, string pluginDir)
    {
        if (string.IsNullOrEmpty(template)) return "";

        string result = template
            .Replace("{imagePath}", imagePath ?? "", StringComparison.OrdinalIgnoreCase)
            .Replace("{imageFilePath}", imagePath ?? "", StringComparison.OrdinalIgnoreCase)
            .Replace("{pluginDir}", pluginDir, StringComparison.OrdinalIgnoreCase)
            .Replace("{date}", DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"), StringComparison.OrdinalIgnoreCase);

        if (!string.IsNullOrEmpty(imagePath))
        {
            result = result
                .Replace("{imageFileName}", Path.GetFileName(imagePath), StringComparison.OrdinalIgnoreCase)
                .Replace("{imageName}", Path.GetFileNameWithoutExtension(imagePath), StringComparison.OrdinalIgnoreCase);
        }

        return result;
    }

    private static List<string> SplitArguments(string input)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        bool inQuotes = false;
        char quote = '\0';

        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (inQuotes)
            {
                if (c == quote) inQuotes = false;
                else if (c == '\\' && i + 1 < input.Length && (input[i + 1] == quote || input[i + 1] == '\\'))
                    current.Append(input[++i]);
                else
                    current.Append(c);
            }
            else if (c == '"' || c == '\'')
            {
                inQuotes = true;
                quote = c;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (current.Length > 0)
                {
                    result.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(c);
            }
        }

        if (current.Length > 0) result.Add(current.ToString());
        return result;
    }

    private static string SaveTempImage(Bitmap image, string pluginId)
    {
        string dir = Path.Combine(TempRoot, SanitizeSegment(pluginId));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, $"shot_{DateTime.Now:yyyyMMdd_HHmmss_fff}_{Guid.NewGuid():N}.png");
        image.Save(path, ImageFormat.Png);
        return path;
    }

    private static void CleanupTempFiles()
    {
        try
        {
            if (!Directory.Exists(TempRoot)) return;
            DateTime cutoff = DateTime.UtcNow.AddDays(-1);
            foreach (var file in Directory.EnumerateFiles(TempRoot, "*.png", SearchOption.AllDirectories))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoff) File.Delete(file);
                }
                catch { }
            }
        }
        catch { }
    }

    private static string SanitizeSegment(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "plugin";

        var builder = new StringBuilder(value.Length);
        foreach (char c in value)
            builder.Append(char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_');

        string result = builder.ToString().Trim('.', '_');
        return result.Length == 0 ? "plugin" : result;
    }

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
