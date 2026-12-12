using CrispShot;
using Xunit;

namespace CrispShot.Tests;

public sealed class UploadValidationTests
{
    private static UploadSettings Webhook(string url) => new()
    {
        TargetType = UploadTargetType.Webhook,
        WebhookUrl = url
    };

    [Theory]
    [InlineData("https://example.com/upload")]
    [InlineData("https://example.com:8443/hook?x=1")]
    [InlineData("http://localhost:8080/upload")]
    [InlineData("http://127.0.0.1:9000/hook")]
    [InlineData("http://[::1]:9000/hook")]
    public void Webhook_AcceptsHttpsAndLoopback(string url)
    {
        UploadService.Validate(Webhook(url));
    }

    [Theory]
    [InlineData("http://example.com/upload")]
    [InlineData("http://192.168.1.10/upload")]
    [InlineData("ftp://example.com/upload")]
    [InlineData("not a url")]
    [InlineData("file:///C:/temp/x.png")]
    public void Webhook_RejectsInsecureOrInvalidUrls(string url)
    {
        Assert.Throws<InvalidOperationException>(() => UploadService.Validate(Webhook(url)));
    }

    [Fact]
    public void Nextcloud_RequiresHttps()
    {
        var settings = new UploadSettings
        {
            TargetType = UploadTargetType.Nextcloud,
            NextcloudBaseUrl = "http://cloud.example.com",
            NextcloudUsername = "user",
            NextcloudAppPassword = "secret"
        };
        Assert.Throws<InvalidOperationException>(() => UploadService.Validate(settings));
    }

    [Fact]
    public void S3_AllowsLocalMinioOverHttp()
    {
        var settings = new UploadSettings
        {
            TargetType = UploadTargetType.S3Compatible,
            S3Endpoint = "http://localhost:9000",
            S3Bucket = "shots",
            S3AccessKey = "key",
            S3SecretKey = "secret"
        };
        UploadService.Validate(settings);
    }

    [Fact]
    public void IsSecureUploadUri_AllowsHttpsOnly()
    {
        Assert.True(UploadService.IsSecureUploadUri(new Uri("https://example.com")));
        Assert.True(UploadService.IsSecureUploadUri(new Uri("http://localhost")));
        Assert.False(UploadService.IsSecureUploadUri(new Uri("http://example.com")));
    }

    [Theory]
    [InlineData("Request to https://example.com/hook?token=secret failed", "Request to https://example.com/... failed")]
    [InlineData("Connect http://localhost:9000/bucket?sig=abc", "Connect http://localhost:9000/...")]
    [InlineData("No URL here", "No URL here")]
    public void RedactUrls_RemovesQueryStringsFromErrors(string input, string expected)
    {
        string actual = UploadService.RedactUrls(input);
        Assert.Equal(expected, actual);
        Assert.DoesNotContain("secret", actual);
        Assert.DoesNotContain("sig=", actual);
    }
}
