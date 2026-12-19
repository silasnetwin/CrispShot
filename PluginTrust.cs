// CrispShot - fast Windows screenshot tool
namespace CrispShot;

/// <summary>
/// Security rules for file-based plugins: URL schemes, path containment and a
/// stable fingerprint used to remember which plugin version the user trusted.
/// </summary>
internal static class PluginTrust
{
    private const long MaxHashedFileBytes = 8 * 1024 * 1024;

    public static string ComputeFingerprint(DynamicPlugin plugin)
    {
        var a = plugin.Action;
        var sb = new System.Text.StringBuilder(320);
        sb.AppendLine(plugin.Id ?? "");
        sb.AppendLine(plugin.Name ?? "");
        sb.AppendLine(plugin.Version ?? "");
        sb.AppendLine(plugin.PluginDir ?? "");
        sb.AppendLine(a.Kind.ToString());
        sb.AppendLine(a.Script ?? "");
        sb.AppendLine(a.Command ?? "");
        sb.AppendLine(a.Arguments ?? "");
        sb.AppendLine(a.Url ?? "");
        sb.AppendLine(a.Text ?? "");

        // Include the referenced script/executable so editing run.ps1 (or
        // swapping a bundled tool) invalidates the approval, not just editing
        // the plugin JSON.
        if (a.Kind == DynamicPluginKind.PowerShell)
            AppendReferencedFile(sb, "script", plugin.PluginDir, a.Script, ".ps1");
        else if (a.Kind == DynamicPluginKind.Process)
            AppendReferencedFile(sb, "command", plugin.PluginDir, a.Command, requiredExtension: null);

        byte[] hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(hash);
    }

    private static void AppendReferencedFile(System.Text.StringBuilder sb, string label, string? directory, string? path, string? requiredExtension)
    {
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(path)) return;

        try
        {
            string candidate = path.Trim().Trim('"');
            if (candidate.Length == 0) return;
            if (!Path.IsPathRooted(candidate)) candidate = Path.Combine(directory, candidate);

            string? resolved = ResolveExistingFile(directory, candidate, requiredExtension);
            if (resolved == null) return;

            var info = new FileInfo(resolved);
            sb.Append(label).Append('=').Append(resolved).Append('|').Append(info.Length).Append('|');
            if (info.Length <= MaxHashedFileBytes)
            {
                using var stream = File.OpenRead(resolved);
                sb.Append(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)));
            }
            else
            {
                // Large binaries: metadata is enough to notice normal updates
                // without hashing hundreds of megabytes on every plugin run.
                sb.Append(info.LastWriteTimeUtc.Ticks);
            }
            sb.AppendLine();
        }
        catch
        {
            // A missing/unreadable file is not part of the fingerprint; the
            // plugin will fail at execution time instead.
        }
    }

    public static string TrustKey(string pluginId) =>
        (pluginId ?? "").Trim().ToLowerInvariant();

    public static bool IsTrusted(AppSettings settings, DynamicPlugin plugin)
    {
        string key = TrustKey(plugin.Id);
        if (key.Length == 0) return false;
        return settings.TrustedPlugins.TryGetValue(key, out var fingerprint)
            && string.Equals(fingerprint, ComputeFingerprint(plugin), StringComparison.OrdinalIgnoreCase);
    }

    public static void Trust(AppSettings settings, DynamicPlugin plugin)
    {
        string key = TrustKey(plugin.Id);
        if (key.Length == 0) return;
        settings.TrustedPlugins[key] = ComputeFingerprint(plugin);
    }

    /// <summary>Only web URLs are allowed; file:, javascript:, shell: etc. are rejected.</summary>
    public static bool IsAllowedUrl(string? value, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var parsed)) return false;
        if (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps) return false;
        if (string.IsNullOrWhiteSpace(parsed.Host)) return false;
        uri = parsed;
        return true;
    }

    /// <summary>
    /// True when <paramref name="path"/> is the directory itself or a file
    /// below it. Guards against ".." traversal and sibling prefixes.
    /// </summary>
    public static bool IsWithinDirectory(string directory, string path)
    {
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(path)) return false;

        try
        {
            string dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            string full = Path.GetFullPath(path);
            return full.Equals(dir, StringComparison.OrdinalIgnoreCase)
                || full.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Resolves symlinks/junctions before the containment check.</summary>
    public static string? ResolveExistingFile(string directory, string path, string? requiredExtension)
    {
        if (!IsWithinDirectory(directory, path)) return null;

        try
        {
            string full = Path.GetFullPath(path);
            var info = new FileInfo(full);
            if (!info.Exists) return null;
            if (requiredExtension != null && !string.Equals(info.Extension, requiredExtension, StringComparison.OrdinalIgnoreCase)) return null;

            // Follow a link target and re-check containment so a symlink inside
            // the plugin folder cannot execute a script outside of it.
            FileSystemInfo resolved = info.ResolveLinkTarget(returnFinalTarget: true) ?? info;
            if (!IsWithinDirectory(directory, resolved.FullName)) return null;
            if (requiredExtension != null && !string.Equals(resolved.Extension, requiredExtension, StringComparison.OrdinalIgnoreCase)) return null;

            return resolved.FullName;
        }
        catch
        {
            return null;
        }
    }
}

