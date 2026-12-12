using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace CrispShot;

internal static class UpdateManager
{
    private const string RepoOwner = "silasnetwin";
    private const string RepoName = "CrispShot";
    private const string AssetName = "CrispShot.exe";

    public enum UpdateCheckStatus
    {
        UpToDate,
        UpdateAvailable,
        NewerThanLatest
    }

    public sealed record UpdateInfo(string Tag, Version Version, string DownloadUrl, string HtmlUrl, long Size, string? Sha256);

    public sealed record UpdateCheckResult(UpdateCheckStatus Status, string LatestTag, UpdateInfo? Update);

    public enum AuthenticodeState { Unsigned, Valid, Invalid }

    public sealed record AuthenticodeResult(AuthenticodeState State, string? Signer);

    /// <summary>Clean, user-facing version without commit metadata, e.g. "1.6.1".</summary>
    public static string CurrentDisplayVersion()
    {
        // Use CrispShot's own assembly, not the entry assembly: this also keeps
        // the version correct in tests/tools that link this file.
        string? informational = typeof(UpdateManager).Assembly
            .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        string v = NormalizeTag(informational
            ?? typeof(UpdateManager).Assembly.GetName().Version?.ToString(3)
            ?? "0.0.0");
        int plus = v.IndexOf('+');
        if (plus >= 0) v = v[..plus];
        int dash = v.IndexOf('-');
        if (dash >= 0) v = v[..dash];
        return v;
    }

    public static string CurrentTag() => CurrentDisplayVersion();

    public static async Task<UpdateCheckResult> CheckForUpdateAsync(CancellationToken ct = default)
    {
        using var http = CreateClient(TimeSpan.FromSeconds(25));
        using var resp = await http.GetAsync($"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest", ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"GitHub antwortete mit HTTP {(int)resp.StatusCode}.");

        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        var root = doc.RootElement;

        string tag = root.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? "") : "";
        string htmlUrl = root.TryGetProperty("html_url", out var htmlEl) ? (htmlEl.GetString() ?? ReleasesPageUrl()) : ReleasesPageUrl();
        Version latest = ParseVersion(tag);
        Version current = ParseVersion(Application.ProductVersion ?? "0.0.0");

        UpdateCheckStatus versionStatus = CompareVersions(current, latest);
        if (versionStatus == UpdateCheckStatus.NewerThanLatest)
            return new UpdateCheckResult(UpdateCheckStatus.NewerThanLatest, tag, null);
        if (versionStatus == UpdateCheckStatus.UpToDate)
            return new UpdateCheckResult(UpdateCheckStatus.UpToDate, tag, null);

        string? downloadUrl = null;
        string? sha256 = null;
        long size = 0;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                string? name = a.TryGetProperty("name", out var n) ? n.GetString() : null;
                if (!string.Equals(name, AssetName, StringComparison.OrdinalIgnoreCase)) continue;
                downloadUrl = a.TryGetProperty("browser_download_url", out var d) ? d.GetString() : null;
                size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var sz) ? sz : 0;
                sha256 = a.TryGetProperty("digest", out var digest) ? ParseSha256Digest(digest.GetString()) : null;
                break;
            }
        }

        if (string.IsNullOrWhiteSpace(downloadUrl))
            throw new InvalidOperationException($"Release {tag} enthält kein Asset \"{AssetName}\".");

        var update = new UpdateInfo(tag, latest, downloadUrl, htmlUrl, size, sha256);
        return new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, tag, update);
    }

    public static async Task<string> DownloadUpdateAsync(UpdateInfo update, CancellationToken ct = default)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "CrispShot-Update");
        Directory.CreateDirectory(tempDir);
        string tempFile = Path.Combine(tempDir, $"CrispShot-{update.Tag}.exe");

        try
        {
            using var http = CreateClient(TimeSpan.FromMinutes(10));
            using var resp = await http.GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();

            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var dst = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                byte[] buffer = new byte[81920];
                int read;
                while ((read = await src.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    sha.AppendData(buffer, 0, read);
                }
            }

            var fi = new FileInfo(tempFile);
            if (!fi.Exists || fi.Length < 1024 * 1024)
                throw new InvalidOperationException("Die heruntergeladene Update-Datei ist ungültig.");

            if (update.Size > 0 && fi.Length != update.Size)
                throw new InvalidOperationException("Die heruntergeladene Update-Datei ist unvollständig.");

            if (!string.IsNullOrWhiteSpace(update.Sha256))
            {
                string actual = Convert.ToHexString(sha.GetHashAndReset());
                if (!actual.Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Die SHA-256-Prüfsumme des Updates stimmt nicht. Der Download wurde verworfen.");
            }

            // If a future release is Authenticode-signed, a broken signature is
            // always fatal. Unsigned releases still pass because the SHA-256
            // digest above already pins the exact bytes published on GitHub.
            var signature = VerifyAuthenticode(tempFile);
            switch (signature.State)
            {
                case AuthenticodeState.Invalid:
                    throw new InvalidOperationException("Die Authenticode-Signatur des Updates ist ungültig. Der Download wurde verworfen.");
                case AuthenticodeState.Valid:
                    AppLog.Info($"Update {update.Tag} is Authenticode-signed by '{signature.Signer}'.");
                    break;
                default:
                    AppLog.Warn($"Update {update.Tag} is not Authenticode-signed; SHA-256 verification only.");
                    break;
            }

            return tempFile;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Update download for {update.Tag} failed.", ex);
            try { File.Delete(tempFile); } catch { }
            throw;
        }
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
        catch (Exception ex)
        {
            AppLog.Warn("Could not open the releases page.", ex);
        }
    }

    public static string ReleasesPageUrl() => $"https://github.com/{RepoOwner}/{RepoName}/releases/latest";

    private static HttpClient CreateClient(TimeSpan? timeout = null)
    {
        var http = new HttpClient();
        http.Timeout = timeout ?? TimeSpan.FromSeconds(20);
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"CrispShot/{CurrentDisplayVersion()}");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    internal static UpdateCheckStatus CompareVersions(Version current, Version latest)
    {
        if (latest < current) return UpdateCheckStatus.NewerThanLatest;
        if (latest == current) return UpdateCheckStatus.UpToDate;
        return UpdateCheckStatus.UpdateAvailable;
    }

    /// <summary>
    /// Checks the embedded Authenticode signature with WinVerifyTrust. Returns
    /// Unsigned for files without a signature (the normal state today), Valid
    /// for a trusted signature, and Invalid for a broken/untrusted signature.
    /// </summary>
    internal static AuthenticodeResult VerifyAuthenticode(string filePath)
    {
        // WinVerifyTrust reports TRUST_E_NOSIGNATURE for unsigned files. Check
        // for an embedded certificate first so unsigned releases are not
        // treated as tampered.
        try
        {
#pragma warning disable SYSLIB0057 // X509CertificateLoader cannot read a signed PE file
            using var certificate = X509Certificate.CreateFromSignedFile(filePath);
#pragma warning restore SYSLIB0057
        }
        catch (CryptographicException)
        {
            return new AuthenticodeResult(AuthenticodeState.Unsigned, null);
        }
        catch (Exception ex)
        {
            // Fail closed: if the signature cannot be inspected, do not treat
            // the file as a normal unsigned release.
            AppLog.Warn("Authenticode inspection failed.", ex);
            return new AuthenticodeResult(AuthenticodeState.Invalid, null);
        }

        IntPtr fileInfoPtr = IntPtr.Zero;
        IntPtr trustDataPtr = IntPtr.Zero;
        var trustData = new WinTrustData();
        bool stateActionSet = false;

        try
        {
            var fileInfo = new WinTrustFileInfo
            {
                cbStruct = Marshal.SizeOf<WinTrustFileInfo>(),
                pcwszFilePath = filePath
            };
            fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);

            trustData = new WinTrustData
            {
                cbStruct = Marshal.SizeOf<WinTrustData>(),
                dwUIChoice = 2,             // WTD_UI_NONE
                fdwRevocationChecks = 0,    // WTD_REVOKE_NONE
                dwUnionChoice = 1,          // WTD_CHOICE_FILE
                pFile = fileInfoPtr,
                dwStateAction = 1,          // WTD_STATEACTION_VERIFY
                dwProvFlags = 0x1000        // WTD_CACHE_ONLY_URL_RETRIEVAL
            };
            trustDataPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustData>());
            Marshal.StructureToPtr(trustData, trustDataPtr, false);
            stateActionSet = true;

            var action = WinTrustActionGenericVerifyV2;
            int result = WinVerifyTrust(IntPtr.Zero, ref action, trustDataPtr);
            if (result != 0)
            {
                AppLog.Warn($"Authenticode verification failed with 0x{result:X8}.");
                return new AuthenticodeResult(AuthenticodeState.Invalid, null);
            }

            string? signer = null;
            try
            {
#pragma warning disable SYSLIB0057 // X509CertificateLoader cannot read a signed PE file
                using var certificate = X509Certificate.CreateFromSignedFile(filePath);
#pragma warning restore SYSLIB0057
                signer = certificate.Subject;
            }
            catch { /* signer name is only informational */ }

            return new AuthenticodeResult(AuthenticodeState.Valid, signer);
        }
        catch (Exception ex)
        {
            AppLog.Warn("Authenticode verification could not run.", ex);
            return new AuthenticodeResult(AuthenticodeState.Unsigned, null);
        }
        finally
        {
            if (stateActionSet && trustDataPtr != IntPtr.Zero)
            {
                trustData.dwStateAction = 2; // WTD_STATEACTION_CLOSE
                Marshal.StructureToPtr(trustData, trustDataPtr, false);
                var action = WinTrustActionGenericVerifyV2;
                try { WinVerifyTrust(IntPtr.Zero, ref action, trustDataPtr); } catch { }
            }
            if (trustDataPtr != IntPtr.Zero) Marshal.FreeHGlobal(trustDataPtr);
            if (fileInfoPtr != IntPtr.Zero) Marshal.FreeHGlobal(fileInfoPtr);
        }
    }

    private static readonly Guid WinTrustActionGenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid actionId, IntPtr trustData);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        public int cbStruct;
        public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public int cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public int dwUIChoice;
        public int fdwRevocationChecks;
        public int dwUnionChoice;
        public IntPtr pFile;
        public int dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public int dwProvFlags;
        public int dwUIContext;
        public IntPtr pSignatureSettings;
    }

    private static string? ParseSha256Digest(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest)) return null;
        digest = digest.Trim();
        const string prefix = "sha256:";
        if (!digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        string hex = digest[prefix.Length..].Trim();
        return hex.Length == 64 && hex.All(Uri.IsHexDigit) ? hex : null;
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
