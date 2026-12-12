using System.Text.Json;
using System.Text.Json.Serialization;
using CrispShot;
using Xunit;

namespace CrispShot.Tests;

public sealed class SecretProtectionTests
{
    [Fact]
    public void Dpapi_RoundTripsUnicodeSecret()
    {
        string secret = "s3cr3t-äöü-🔒";
        string encrypted = SecretProtection.Protect(secret);

        Assert.NotEqual(secret, encrypted);
        Assert.DoesNotContain(secret, encrypted);
        Assert.Equal(secret, SecretProtection.Unprotect(encrypted));
    }

    [Fact]
    public void JsonConverter_NeverWritesPlaintext()
    {
        string secret = "app-password-123";
        var options = new JsonSerializerOptions();
        string json = JsonSerializer.Serialize(new Container { Password = secret }, options);

        Assert.Contains("dpapi:", json);
        Assert.DoesNotContain(secret, json);

        var restored = JsonSerializer.Deserialize<Container>(json, options);
        Assert.Equal(secret, restored?.Password);
    }

    [Fact]
    public void JsonConverter_LeavesEmptyValuesEmpty()
    {
        string json = JsonSerializer.Serialize(new Container { Password = "" });
        Assert.Contains("\"Password\":\"\"", json);
    }

    private sealed class Container
    {
        [JsonConverter(typeof(ProtectedStringConverter))]
        public string Password { get; set; } = "";
    }
}
