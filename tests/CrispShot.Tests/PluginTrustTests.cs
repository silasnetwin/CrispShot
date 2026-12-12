using CrispShot;
using Xunit;

namespace CrispShot.Tests;

public sealed class PluginTrustTests
{
    private static DynamicPlugin Plugin(string script = "Write-Output hello") => new()
    {
        Id = "com.example.shot",
        Name = "Example",
        Version = "1.0.0",
        PluginDir = Path.Combine(Path.GetTempPath(), "CrispShotTests", "com.example.shot"),
        Action = new DynamicPluginAction
        {
            Kind = DynamicPluginKind.PowerShell,
            Script = script
        }
    };

    [Theory]
    [InlineData("https://example.com/path", true)]
    [InlineData("http://localhost:8080/x", true)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("shell:startup", false)]
    [InlineData("calc.exe", false)]
    public void UrlPolicy_AllowsWebUrlsOnly(string url, bool allowed)
    {
        Assert.Equal(allowed, PluginTrust.IsAllowedUrl(url, out _));
    }

    [Fact]
    public void PathContainment_RejectsTraversalAndSiblingPrefix()
    {
        string dir = Path.Combine(Path.GetTempPath(), "CrispShotTests", "plugins", "demo");
        string inside = Path.Combine(dir, "run.ps1");
        string traversal = Path.Combine(dir, "..", "other", "run.ps1");
        string sibling = dir + "-evil";

        Assert.True(PluginTrust.IsWithinDirectory(dir, inside));
        Assert.False(PluginTrust.IsWithinDirectory(dir, traversal));
        Assert.False(PluginTrust.IsWithinDirectory(dir, sibling));
    }

    [Fact]
    public void Fingerprint_ChangesWhenThePluginChanges()
    {
        var settings = new AppSettings();
        var plugin = Plugin();

        Assert.False(PluginTrust.IsTrusted(settings, plugin));
        PluginTrust.Trust(settings, plugin);
        Assert.True(PluginTrust.IsTrusted(settings, plugin));

        var changed = Plugin("Write-Output changed");
        Assert.NotEqual(PluginTrust.ComputeFingerprint(plugin), PluginTrust.ComputeFingerprint(changed));
        Assert.False(PluginTrust.IsTrusted(settings, changed));
    }

    [Fact]
    public void Fingerprint_ChangesWhenTheReferencedScriptChanges()
    {
        string dir = Path.Combine(Path.GetTempPath(), "CrispShotTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string script = Path.Combine(dir, "run.ps1");
        File.WriteAllText(script, "Write-Output first");

        var settings = new AppSettings();
        var plugin = new DynamicPlugin
        {
            Id = "com.example.script",
            Name = "Script",
            Version = "1.0.0",
            PluginDir = dir,
            Action = new DynamicPluginAction
            {
                Kind = DynamicPluginKind.PowerShell,
                Script = "run.ps1"
            }
        };

        try
        {
            PluginTrust.Trust(settings, plugin);
            Assert.True(PluginTrust.IsTrusted(settings, plugin));

            File.WriteAllText(script, "Write-Output second");
            Assert.False(PluginTrust.IsTrusted(settings, plugin));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ResolveExistingFile_AcceptsFileInsidePluginFolder()
    {
        string dir = Path.Combine(Path.GetTempPath(), "CrispShotTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "plugin.ps1");
        File.WriteAllText(file, "Write-Output ok");

        try
        {
            Assert.Equal(Path.GetFullPath(file), PluginTrust.ResolveExistingFile(dir, file, ".ps1"));
            Assert.Equal(Path.GetFullPath(file), PluginTrust.ResolveExistingFile(dir, file, null));
            Assert.Null(PluginTrust.ResolveExistingFile(dir, file, ".exe"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
