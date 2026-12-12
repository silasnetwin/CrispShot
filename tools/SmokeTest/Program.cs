using System.Text.Json;
using System.Text.Json.Serialization;
using CrispShot;

int failures = 0;

void Check(string name, bool ok)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}");
    if (!ok) failures++;
}

// DPAPI credential protection
string secret = "s3cr3t-\u00e4\u00f6\u00fc-123";
string encrypted = SecretProtection.Protect(secret);
Check("DPAPI roundtrip", SecretProtection.Unprotect(encrypted) == secret);
Check("DPAPI output contains no plaintext", !encrypted.Contains(secret, StringComparison.Ordinal));

// JSON persistence uses the protected form and restores the value
var options = new JsonSerializerOptions();
string json = JsonSerializer.Serialize(new TestSettings { Password = secret }, options);
Check("JSON uses dpapi prefix", json.Contains("\"dpapi:", StringComparison.Ordinal));
Check("JSON contains no plaintext", !json.Contains(secret, StringComparison.Ordinal));
var restored = JsonSerializer.Deserialize<TestSettings>(json, options);
Check("JSON roundtrip", restored?.Password == secret);

// Update version classification
Check("older app -> update available",
    UpdateManager.CompareVersions(new Version(1, 6, 0), new Version(1, 6, 1)) == UpdateManager.UpdateCheckStatus.UpdateAvailable);
Check("same version -> up to date",
    UpdateManager.CompareVersions(new Version(1, 6, 1), new Version(1, 6, 1)) == UpdateManager.UpdateCheckStatus.UpToDate);
Check("newer app -> ahead of latest release",
    UpdateManager.CompareVersions(new Version(1, 6, 1), new Version(1, 6, 0)) == UpdateManager.UpdateCheckStatus.NewerThanLatest);

Console.WriteLine(failures == 0 ? "All smoke tests passed." : $"{failures} smoke test(s) failed.");
return failures == 0 ? 0 : 1;

public sealed class TestSettings
{
    [JsonConverter(typeof(ProtectedStringConverter))]
    public string Password { get; set; } = "";
}
