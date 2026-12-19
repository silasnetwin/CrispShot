// CrispShot - fast Windows screenshot tool
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace CrispShot;

public enum UploadTargetType
{
    Webhook,
    Nextcloud,
    S3Compatible
}

public sealed class UploadSettings
{
    public UploadTargetType TargetType { get; set; } = UploadTargetType.Webhook;

    // Webhook (multipart POST)
    [JsonConverter(typeof(ProtectedStringConverter))]
    public string WebhookUrl { get; set; } = "";
    public string WebhookFieldName { get; set; } = "file";
    public string WebhookResponseUrlJsonPath { get; set; } = "url"; // dot path, or empty = use raw response text
    [JsonConverter(typeof(ProtectedStringConverter))]
    public string WebhookHeaders { get; set; } = ""; // one per line: Name: Value

    // Nextcloud (WebDAV PUT + OCS share)
    public string NextcloudBaseUrl { get; set; } = ""; // e.g. https://cloud.example.com
    public string NextcloudUsername { get; set; } = "";
    [JsonConverter(typeof(ProtectedStringConverter))]
    public string NextcloudAppPassword { get; set; } = "";
    public string NextcloudRemoteFolder { get; set; } = "CrispShot";
    public bool NextcloudCreatePublicShare { get; set; } = true;

    // S3 compatible (SigV4 PUT)
    public string S3Endpoint { get; set; } = ""; // e.g. https://s3.eu-central-1.amazonaws.com or https://minio.local:9000
    public string S3Region { get; set; } = "us-east-1";
    public string S3Bucket { get; set; } = "";
    public string S3AccessKey { get; set; } = "";
    [JsonConverter(typeof(ProtectedStringConverter))]
    public string S3SecretKey { get; set; } = "";
    public string S3Prefix { get; set; } = "crispshot/";
    public string S3PublicBaseUrl { get; set; } = ""; // optional; if empty derived from endpoint/bucket
    public bool S3UsePathStyle { get; set; } = true;

    public bool CopyLinkToClipboard { get; set; } = true;
    public bool SaveHistory { get; set; } = true;

    public UploadSettings Clone() => new()
    {
        TargetType = TargetType,
        WebhookUrl = WebhookUrl,
        WebhookFieldName = WebhookFieldName,
        WebhookResponseUrlJsonPath = WebhookResponseUrlJsonPath,
        WebhookHeaders = WebhookHeaders,
        NextcloudBaseUrl = NextcloudBaseUrl,
        NextcloudUsername = NextcloudUsername,
        NextcloudAppPassword = NextcloudAppPassword,
        NextcloudRemoteFolder = NextcloudRemoteFolder,
        NextcloudCreatePublicShare = NextcloudCreatePublicShare,
        S3Endpoint = S3Endpoint,
        S3Region = S3Region,
        S3Bucket = S3Bucket,
        S3AccessKey = S3AccessKey,
        S3SecretKey = S3SecretKey,
        S3Prefix = S3Prefix,
        S3PublicBaseUrl = S3PublicBaseUrl,
        S3UsePathStyle = S3UsePathStyle,
        CopyLinkToClipboard = CopyLinkToClipboard,
        SaveHistory = SaveHistory
    };
}

public sealed class UploadHistoryEntry
{
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.Now;
    public string FileName { get; set; } = "";
    public string Url { get; set; } = "";
    public string TargetType { get; set; } = "";
    public bool Success { get; set; }
    public string? Error { get; set; }
}

public sealed class UploadResult
{
    public bool Success { get; set; }
    public string? Url { get; set; }
    public string? Error { get; set; }
    public string? TargetLabel { get; set; }
}

internal static class UploadService
{
    private static readonly HttpClient Http = CreateHttp();
    private static readonly object HistoryGate = new();
    private static readonly string HistoryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "CrispSuite", "crispshot-upload-history.json");

    private static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("CrispShot/1.0 (+https://github.com/silasnetwin/CrispShot)");
        return h;
    }

    public static void Validate(UploadSettings s)
    {
        switch (s.TargetType)
        {
            case UploadTargetType.Webhook:
                if (string.IsNullOrWhiteSpace(s.WebhookUrl)) throw new InvalidOperationException("Webhook-URL fehlt.");
                RequireSecureWebUrl(s.WebhookUrl, "Webhook-URL");
                break;
            case UploadTargetType.Nextcloud:
                if (string.IsNullOrWhiteSpace(s.NextcloudBaseUrl)) throw new InvalidOperationException("Nextcloud-URL fehlt.");
                if (string.IsNullOrWhiteSpace(s.NextcloudUsername)) throw new InvalidOperationException("Nextcloud-Benutzername fehlt.");
                if (string.IsNullOrWhiteSpace(s.NextcloudAppPassword)) throw new InvalidOperationException("Nextcloud App-Passwort fehlt.");
                RequireSecureWebUrl(s.NextcloudBaseUrl, "Nextcloud-URL");
                break;
            case UploadTargetType.S3Compatible:
                if (string.IsNullOrWhiteSpace(s.S3Endpoint)) throw new InvalidOperationException("S3 Endpoint fehlt.");
                if (string.IsNullOrWhiteSpace(s.S3Bucket)) throw new InvalidOperationException("S3 Bucket fehlt.");
                if (string.IsNullOrWhiteSpace(s.S3AccessKey)) throw new InvalidOperationException("S3 Access Key fehlt.");
                if (string.IsNullOrWhiteSpace(s.S3SecretKey)) throw new InvalidOperationException("S3 Secret Key fehlt.");
                RequireSecureWebUrl(s.S3Endpoint, "S3 Endpoint");
                break;
            default:
                throw new InvalidOperationException("Unbekannter Upload-Typ.");
        }
    }

    /// <summary>
    /// HTTPS is required for upload targets so screenshots and credentials are
    /// never sent in clear text. Loopback addresses are allowed for local test
    /// servers (for example a local MinIO or webhook receiver).
    /// </summary>
    internal static bool IsSecureUploadUri(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps || uri.IsLoopback;

    private static void RequireSecureWebUrl(string value, string label)
    {
        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException($"{label} ist ungültig.");

        if (!IsSecureUploadUri(uri))
            throw new InvalidOperationException(
                $"{label} muss mit https:// beginnen. Unverschlüsseltes http:// ist nur für localhost erlaubt.");
    }

    public static async Task<UploadResult> UploadPngAsync(UploadSettings settings, byte[] pngBytes, string fileName, CancellationToken ct = default)
    {
        Validate(settings);
        try
        {
            var url = settings.TargetType switch
            {
                UploadTargetType.Webhook => await UploadWebhookAsync(settings, pngBytes, fileName, ct).ConfigureAwait(false),
                UploadTargetType.Nextcloud => await UploadNextcloudAsync(settings, pngBytes, fileName, ct).ConfigureAwait(false),
                UploadTargetType.S3Compatible => await UploadS3Async(settings, pngBytes, fileName, ct).ConfigureAwait(false),
                _ => throw new InvalidOperationException("Unbekannter Upload-Typ.")
            };

            var result = new UploadResult { Success = true, Url = url, TargetLabel = settings.TargetType.ToString() };
            if (settings.SaveHistory) AppendHistory(new UploadHistoryEntry { FileName = fileName, Url = url ?? "", TargetType = settings.TargetType.ToString(), Success = true });
            return result;
        }
        catch (Exception ex)
        {
            string safeError = RedactUrls(ex.Message);
            AppLog.Warn($"Upload to {settings.TargetType} failed ({ex.GetType().Name}): {safeError}");
            if (settings.SaveHistory) AppendHistory(new UploadHistoryEntry { FileName = fileName, Url = "", TargetType = settings.TargetType.ToString(), Success = false, Error = safeError });
            return new UploadResult { Success = false, Error = safeError, TargetLabel = settings.TargetType.ToString() };
        }
    }

    /// <summary>
    /// Removes query strings and fragments from URLs in error messages. Webhook
    /// URLs can carry tokens, and upload history/logs must not persist them.
    /// </summary>
    internal static string RedactUrls(string message)
    {
        if (string.IsNullOrEmpty(message)) return message;
        return Regex.Replace(message, @"https?://[^\s""'<>]+", match =>
        {
            return Uri.TryCreate(match.Value, UriKind.Absolute, out var uri)
                ? $"{uri.Scheme}://{uri.Authority}/..."
                : "<url>";
        }, RegexOptions.IgnoreCase);
    }

    private static async Task<string> UploadWebhookAsync(UploadSettings s, byte[] pngBytes, string fileName, CancellationToken ct)
    {
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(pngBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        string field = string.IsNullOrWhiteSpace(s.WebhookFieldName) ? "file" : s.WebhookFieldName.Trim();
        form.Add(fileContent, field, fileName);

        using var req = new HttpRequestMessage(HttpMethod.Post, s.WebhookUrl.Trim());
        req.Content = form;
        ApplyCustomHeaders(req, s.WebhookHeaders);

        using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Webhook-Upload fehlgeschlagen ({(int)resp.StatusCode}): {TrimForError(body)}");

        string? url = ExtractUrlFromResponse(body, s.WebhookResponseUrlJsonPath);
        if (string.IsNullOrWhiteSpace(url))
            throw new InvalidOperationException("Webhook-Antwort enthielt keinen Link. Pruefe 'Response URL JSON-Pfad'.");
        return url.Trim();
    }

    private static async Task<string> UploadNextcloudAsync(UploadSettings s, byte[] pngBytes, string fileName, CancellationToken ct)
    {
        string baseUrl = s.NextcloudBaseUrl.Trim().TrimEnd('/');
        string user = s.NextcloudUsername.Trim();
        string pass = s.NextcloudAppPassword; // app passwords may contain spaces
        string folder = (s.NextcloudRemoteFolder ?? "CrispShot").Trim().Trim('/');

        // Ensure remote folder exists (MKCOL is idempotent enough; 405 means already exists)
        if (!string.IsNullOrEmpty(folder))
        {
            string folderUrl = $"{baseUrl}/remote.php/dav/files/{Uri.EscapeDataString(user)}/{EscapePathSegments(folder)}";
            using var mkcol = new HttpRequestMessage(new HttpMethod("MKCOL"), folderUrl);
            ApplyBasicAuth(mkcol, user, pass);
            using var mkcolResp = await Http.SendAsync(mkcol, ct).ConfigureAwait(false);
            // 201 created, 405 already exists, 301/302 redirect ok-ish; ignore others only if not fatal
            int code = (int)mkcolResp.StatusCode;
            if (code >= 400 && code != 405 && code != 409) // 409 can happen if parent missing; try to continue upload anyway
            {
                // try to continue; some servers behave oddly
            }
        }

        string remotePath = string.IsNullOrEmpty(folder) ? fileName : $"{folder}/{fileName}";
        string putUrl = $"{baseUrl}/remote.php/dav/files/{Uri.EscapeDataString(user)}/{EscapePathSegments(remotePath)}";

        using (var put = new HttpRequestMessage(HttpMethod.Put, putUrl))
        {
            put.Content = new ByteArrayContent(pngBytes);
            put.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            ApplyBasicAuth(put, user, pass);
            using var putResp = await Http.SendAsync(put, ct).ConfigureAwait(false);
            if (!putResp.IsSuccessStatusCode)
            {
                string body = await putResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                throw new InvalidOperationException($"Nextcloud Upload fehlgeschlagen ({(int)putResp.StatusCode}): {TrimForError(body)}");
            }
        }

        if (!s.NextcloudCreatePublicShare)
            return putUrl; // direct WebDAV URL (requires auth) as fallback

        // Create public share link via OCS
        string ocsUrl = $"{baseUrl}/ocs/v2.php/apps/files_sharing/api/v1/shares";
        using var shareReq = new HttpRequestMessage(HttpMethod.Post, ocsUrl);
        ApplyBasicAuth(shareReq, user, pass);
        shareReq.Headers.Add("OCS-APIRequest", "true");
        shareReq.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        shareReq.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["path"] = "/" + remotePath,
            ["shareType"] = "3", // public link
            ["permissions"] = "1" // read
        });

        using var shareResp = await Http.SendAsync(shareReq, ct).ConfigureAwait(false);
        string shareBody = await shareResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!shareResp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Nextcloud Share-Link fehlgeschlagen ({(int)shareResp.StatusCode}): {TrimForError(shareBody)}");

        string? link = ExtractJsonDotPath(shareBody, "ocs.data.url")
                       ?? ExtractJsonDotPath(shareBody, "data.url")
                       ?? ExtractJsonDotPath(shareBody, "url");
        if (string.IsNullOrWhiteSpace(link))
            throw new InvalidOperationException("Nextcloud-Antwort enthielt keinen Share-Link.");
        return link.Trim();
    }

    private static async Task<string> UploadS3Async(UploadSettings s, byte[] pngBytes, string fileName, CancellationToken ct)
    {
        string endpoint = s.S3Endpoint.Trim().TrimEnd('/');
        string bucket = s.S3Bucket.Trim();
        string region = string.IsNullOrWhiteSpace(s.S3Region) ? "us-east-1" : s.S3Region.Trim();
        string prefix = (s.S3Prefix ?? "").Trim();
        if (!string.IsNullOrEmpty(prefix) && !prefix.EndsWith('/')) prefix += "/";
        // sanitize filename to a safe key segment
        string safeName = SanitizeFileName(fileName);
        string key = prefix + safeName;

        Uri endpointUri = new Uri(endpoint);
        Uri requestUri;
        string canonicalUri;
        if (s.S3UsePathStyle)
        {
            requestUri = new Uri($"{endpointUri.Scheme}://{endpointUri.Authority}/{Uri.EscapeDataString(bucket)}/{EscapePathSegments(key)}");
            canonicalUri = "/" + EncodeRfc3986(bucket) + "/" + EscapePathSegmentsForCanonical(key);
        }
        else
        {
            // virtual-hosted style: bucket.endpoint/key
            string host = bucket + "." + endpointUri.Host + (endpointUri.IsDefaultPort ? "" : ":" + endpointUri.Port);
            requestUri = new Uri($"{endpointUri.Scheme}://{host}/{EscapePathSegments(key)}");
            canonicalUri = "/" + EscapePathSegmentsForCanonical(key);
        }

        byte[] payloadHash = SHA256.HashData(pngBytes);
        string payloadHashHex = ToHexLower(payloadHash);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string amzDate = now.ToString("yyyyMMdd'T'HHmmss'Z'");
        string dateStamp = now.ToString("yyyyMMdd");
        string hostHeader = requestUri.Host + (requestUri.IsDefaultPort ? "" : ":" + requestUri.Port);

        // Canonical headers (must be sorted, lowercase)
        var canonicalHeaders = $"host:{hostHeader}\n" +
                               $"x-amz-content-sha256:{payloadHashHex}\n" +
                               $"x-amz-date:{amzDate}\n";
        const string signedHeaders = "host;x-amz-content-sha256;x-amz-date";
        string canonicalRequest = string.Join("\n",
            "PUT",
            canonicalUri,
            "", // no query
            canonicalHeaders,
            signedHeaders,
            payloadHashHex);

        string credentialScope = $"{dateStamp}/{region}/s3/aws4_request";
        string stringToSign = string.Join("\n",
            "AWS4-HMAC-SHA256",
            amzDate,
            credentialScope,
            ToHexLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest))));

        byte[] signingKey = GetSignatureKey(s.S3SecretKey, dateStamp, region, "s3");
        string signature = ToHexLower(HmacSha256(signingKey, stringToSign));
        string authorization = $"AWS4-HMAC-SHA256 Credential={s.S3AccessKey.Trim()}/{credentialScope}, SignedHeaders={signedHeaders}, Signature={signature}";

        using var req = new HttpRequestMessage(HttpMethod.Put, requestUri);
        req.Content = new ByteArrayContent(pngBytes);
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        req.Headers.TryAddWithoutValidation("Host", hostHeader);
        req.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
        req.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHashHex);
        req.Headers.TryAddWithoutValidation("Authorization", authorization);

        using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            throw new InvalidOperationException($"S3 Upload fehlgeschlagen ({(int)resp.StatusCode}): {TrimForError(body)}");
        }

        // Build public link
        string publicBase = (s.S3PublicBaseUrl ?? "").Trim().TrimEnd('/');
        if (!string.IsNullOrEmpty(publicBase))
            return $"{publicBase}/{EscapePathSegments(key)}";

        if (s.S3UsePathStyle)
            return $"{endpointUri.Scheme}://{endpointUri.Authority}/{Uri.EscapeDataString(bucket)}/{EscapePathSegments(key)}";

        return $"{endpointUri.Scheme}://{bucket}.{endpointUri.Host}{(endpointUri.IsDefaultPort ? "" : ":" + endpointUri.Port)}/{EscapePathSegments(key)}";
    }

    private static void ApplyCustomHeaders(HttpRequestMessage req, string? headers)
    {
        if (string.IsNullOrWhiteSpace(headers)) return;
        foreach (var rawLine in headers.Replace("\r\n", "\n").Split('\n'))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line)) continue;
            int idx = line.IndexOf(':');
            if (idx <= 0) continue;
            string name = line[..idx].Trim();
            string value = line[(idx + 1)..].Trim();
            if (string.IsNullOrEmpty(name)) continue;
            if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)) continue;
            req.Headers.TryAddWithoutValidation(name, value);
        }
    }

    private static void ApplyBasicAuth(HttpRequestMessage req, string user, string pass)
    {
        string token = Convert.ToBase64String(Encoding.UTF8.GetBytes(user + ":" + pass));
        req.Headers.Authorization = new AuthenticationHeaderValue("Basic", token);
    }

    private static string EscapePathSegments(string path)
    {
        // preserve slashes, escape each segment
        return string.Join("/", path.Split('/').Select(Uri.EscapeDataString));
    }

    private static string EscapePathSegmentsForCanonical(string path)
    {
        // RFC3986 for SigV4 canonical URI (each segment encoded)
        return string.Join("/", path.Split('/').Select(EncodeRfc3986));
    }

    private static string SanitizeFileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "screenshot.png";
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = name.Trim();
        return string.IsNullOrEmpty(name) ? "screenshot.png" : name;
    }

    private static string TrimForError(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return "(keine Details)";
        body = body.Trim();
        return body.Length > 300 ? body[..300] + "..." : body;
    }

    private static string? ExtractUrlFromResponse(string body, string? jsonPath)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        body = body.Trim();

        // Try JSON first
        string? fromJson = ExtractJsonDotPath(body, string.IsNullOrWhiteSpace(jsonPath) ? "url" : jsonPath.Trim());
        if (!string.IsNullOrWhiteSpace(fromJson)) return fromJson;

        // If path was explicitly given and failed, don't fall back to random text
        if (!string.IsNullOrWhiteSpace(jsonPath)) return null;

        // Fallback: raw body is a URL
        if (Uri.TryCreate(body, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps))
            return body;

        // Fallback: find URL in text
        var m = System.Text.RegularExpressions.Regex.Match(body, @"https?://[^\s""'<>]+");
        return m.Success ? m.Value : null;
    }

    private static string? ExtractJsonDotPath(string json, string dotPath)
    {
        try
        {
            JsonNode? node = JsonNode.Parse(json);
            if (node == null) return null;
            foreach (var part in dotPath.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (node is JsonObject obj)
                {
                    // case-insensitive lookup
                    JsonNode? next = null;
                    if (obj.TryGetPropertyValue(part, out next)) { node = next; continue; }
                    var match = obj.FirstOrDefault(kv => string.Equals(kv.Key, part, StringComparison.OrdinalIgnoreCase));
                    if (match.Key == null) return null;
                    node = match.Value;
                }
                else if (node is JsonArray arr && int.TryParse(part, out int idx) && idx >= 0 && idx < arr.Count)
                {
                    node = arr[idx];
                }
                else return null;
            }

            if (node == null) return null;
            if (node is JsonValue v)
            {
                if (v.TryGetValue<string>(out var s)) return s;
                return v.ToJsonString().Trim('"');
            }
            // If the node is an object/array, not a direct URL
            return null;
        }
        catch { return null; }
    }

    public static IReadOnlyList<UploadHistoryEntry> LoadHistory(int max = 50)
    {
        lock (HistoryGate)
        {
            try
            {
                if (!File.Exists(HistoryPath)) return Array.Empty<UploadHistoryEntry>();
                var json = File.ReadAllText(HistoryPath);
                var list = JsonSerializer.Deserialize<List<UploadHistoryEntry>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
                return list.OrderByDescending(x => x.Timestamp).Take(Math.Max(1, max)).ToList();
            }
            catch { return Array.Empty<UploadHistoryEntry>(); }
        }
    }

    private static void AppendHistory(UploadHistoryEntry entry)
    {
        lock (HistoryGate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(HistoryPath)!);
                List<UploadHistoryEntry> list = new();
                if (File.Exists(HistoryPath))
                {
                    try { list = JsonSerializer.Deserialize<List<UploadHistoryEntry>>(File.ReadAllText(HistoryPath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new(); }
                    catch { list = new(); }
                }
                list.Add(entry);
                // keep last 100
                if (list.Count > 100) list = list.OrderByDescending(x => x.Timestamp).Take(100).ToList();
                File.WriteAllText(HistoryPath, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { /* best effort */ }
        }
    }

    public static string HistoryLocation => HistoryPath;

    // --- AWS SigV4 helpers (no external deps) ---
    private static byte[] HmacSha256(byte[] key, string data) =>
        HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));

    private static byte[] GetSignatureKey(string key, string dateStamp, string regionName, string serviceName)
    {
        byte[] kDate = HmacSha256(Encoding.UTF8.GetBytes("AWS4" + key), dateStamp);
        byte[] kRegion = HmacSha256(kDate, regionName);
        byte[] kService = HmacSha256(kRegion, serviceName);
        return HmacSha256(kService, "aws4_request");
    }

    private static string ToHexLower(byte[] bytes)
    {
        var sb = new StringBuilder(bytes.Length * 2);
        foreach (byte b in bytes) sb.Append(b.ToString("x2"));
        return sb.ToString();
    }

    private static string EncodeRfc3986(string value)
    {
        // Uri.EscapeDataString is close but leaves some chars; for S3 keys it's fine in practice.
        // Also encode '*' which EscapeDataString leaves.
        var sb = new StringBuilder();
        foreach (char c in value)
        {
            if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_' || c == '.' || c == '~')
                sb.Append(c);
            else
            {
                foreach (byte b in Encoding.UTF8.GetBytes(c.ToString()))
                    sb.Append('%').Append(b.ToString("X2"));
            }
        }
        return sb.ToString();
    }
}

