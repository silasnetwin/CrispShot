using System.Diagnostics;
using System.Text.Json;

namespace CrispShot;

internal static class UpdateManager
{
    private const string RepoOwner = "silasnetwin";
    private const string RepoName = "CrispShot";
    private const string AssetName = "CrispShot.exe";

    public sealed record UpdateInfo(string Tag, Version Version, string DownloadUrl, string HtmlUrl, long Size);

    public static string CurrentTag() => NormalizeTag(Application.ProductVersion ?? "0.0.0");

    public static async Task<UpdateInfo?> CheckForUpdateAsync(CancellationToken ct = default)
    {
        using var http = CreateClient();
        using var resp = await http.GetAsync($"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest", ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) return null;

        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        var root = doc.RootElement;

        string tag = root.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? "") : "";
        string htmlUrl = root.TryGetProperty("html_url", out var htmlEl) ? (htmlEl.GetString() ?? ReleasesPageUrl()) : ReleasesPageUrl();
        Version latest = ParseVersion(tag);
        Version current = ParseVersion(Application.ProductVersion ?? "0.0.0");
        if (latest <= current) return null;

        string? downloadUrl = null;
        long size = 0;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                string? name = a.TryGetProperty("name", out var n) ? n.GetString() : null;
                if (!string.Equals(name, AssetName, StringComparison.OrdinalIgnoreCase)) continue;
                downloadUrl = a.TryGetProperty("browser_download_url", out var d) ? d.GetString() : null;
                size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var sz) ? sz : 0;
                break;
            }
        }

        if (string.IsNullOrWhiteSpace(downloadUrl)) return null;
        return new UpdateInfo(tag, latest, downloadUrl, htmlUrl, size);
    }

    public static async Task<string> DownloadUpdateAsync(UpdateInfo update, CancellationToken ct = default)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "CrispShot-Update");
        Directory.CreateDirectory(tempDir);
        string tempFile = Path.Combine(tempDir, $"CrispShot-{update.Tag}.exe");

        using var http = CreateClient();
        using var resp = await http.GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        await using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var dst = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await src.CopyToAsync(dst, ct).ConfigureAwait(false);
        }

        var fi = new FileInfo(tempFile);
        if (!fi.Exists || fi.Length < 1024 * 1024)
            throw new InvalidOperationException("Die heruntergeladene Update-Datei ist ungültig.");

        // If release metadata contains a size, sanity check it (allow small drift unlikely, but exact is best).
        if (update.Size > 0 && Math.Abs(fi.Length - update.Size) > 1024)
            throw new InvalidOperationException("Die heruntergeladene Update-Datei ist unvollständig.");

        return tempFile;
    }

    public static void ApplyUpdateAndRestart(string downloadedExePath)
    {
        string? targetExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(targetExe) || !File.Exists(targetExe))
            throw new InvalidOperationException("Installationspfad der laufenden CrispShot.exe konnte nicht ermittelt werden.");

        string scriptPath = Path.Combine(Path.GetTempPath(), "CrispShot-apply-update.cmd");
        int pid = Environment.ProcessId;
        string quotedTarget = Quote(targetExe);
        string quotedSource = Quote(downloadedExePath);
        string quotedScript = Quote(scriptPath);

        // Wait for the current process to exit, replace the exe, restart it, then clean up.
        string script = $"""
@echo off
setlocal enableextensions
for /l %%i in (1,1,120) do (
  tasklist /FI "PID eq {pid}" /NH | find "{pid}" >nul
  if errorlevel 1 goto :replace
  timeout /t 1 /nobreak >nul
)
:replace
copy /y {quotedSource} {quotedTarget} >nul
if errorlevel 1 (
  ping 127.0.0.1 -n 2 >nul
  copy /y {quotedSource} {quotedTarget} >nul
)
start "" {quotedTarget}
del /q {quotedSource} >nul 2>nul
del /q {quotedScript} >nul 2>nul
""";

        File.WriteAllText(scriptPath, script);

        Process.Start(new ProcessStartInfo
        {
            FileName = scriptPath,
            UseShellExecute = true,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        });
    }

    public static void OpenReleasesPage()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = ReleasesPageUrl(),
                UseShellExecute = true
            });
        }
        catch { }
    }

    public static string ReleasesPageUrl() => $"https://github.com/{RepoOwner}/{RepoName}/releases/latest";

    private static HttpClient CreateClient()
    {
        var http = new HttpClient();
        http.Timeout = TimeSpan.FromSeconds(20);
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"CrispShot/{NormalizeTag(Application.ProductVersion ?? "0.0.0")}");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    private static Version ParseVersion(string? value)
    {
        string v = NormalizeTag(value ?? "");
        // ProductVersion can be "1.1.0+commit..." etc.
        int plus = v.IndexOf('+');
        if (plus >= 0) v = v[..plus];
        int dash = v.IndexOf('-');
        if (dash >= 0) v = v[..dash];
        return Version.TryParse(v, out var parsed) ? parsed : new Version(0, 0, 0, 0);
    }

    private static string NormalizeTag(string value)
    {
        value = (value ?? "").Trim();
        if (value.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            value = value[1..];
        return value;
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "") + "\"";
}
