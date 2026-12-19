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
            AppLog.Error($"Plugin '{plugin.Name}' failed.", ex);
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

        if (!PluginTrust.IsAllowedUrl(url, out var uri))
        {
            AppLog.Warn($"Plugin '{plugin.Id}' tried to open a non-web URL: {url}");
            return new DynamicPluginResult(DynamicPluginResultKind.Error,
                Message: $"Plugin '{plugin.Name}': Nur http(s)-URLs sind erlaubt.");
        }

        Process.Start(new ProcessStartInfo { FileName = uri!.AbsoluteUri, UseShellExecute = true });
        return new DynamicPluginResult(DynamicPluginResultKind.Opened, uri.AbsoluteUri);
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

            if (!PluginTrust.IsWithinDirectory(dir, full))
                return null;
            if (!string.Equals(Path.GetExtension(full), ".ps1", StringComparison.OrdinalIgnoreCase))
                return null;

            if (!File.Exists(full)) return full;

            // Resolve symlinks/junctions and verify the target stays inside the plugin folder.
            return PluginTrust.ResolveExistingFile(dir, full, ".ps1");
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

}

