using CrispShot;
using Xunit;

namespace CrispShot.Tests;

public sealed class UpdateTests
{
    [Fact]
    public void OlderApp_GetsUpdate()
    {
        Assert.Equal(UpdateManager.UpdateCheckStatus.UpdateAvailable,
            UpdateManager.CompareVersions(new Version(1, 6, 0), new Version(1, 7, 0)));
    }

    [Fact]
    public void SameVersion_IsUpToDate()
    {
        Assert.Equal(UpdateManager.UpdateCheckStatus.UpToDate,
            UpdateManager.CompareVersions(new Version(1, 7, 0), new Version(1, 7, 0)));
    }

    [Fact]
    public void NewerApp_IsNotDowngraded()
    {
        Assert.Equal(UpdateManager.UpdateCheckStatus.NewerThanLatest,
            UpdateManager.CompareVersions(new Version(1, 7, 1), new Version(1, 7, 0)));
    }

    [Fact]
    public void UnsignedAssembly_IsReportedAsUnsigned()
    {
        string location = typeof(UpdateManager).Assembly.Location;
        Assert.False(string.IsNullOrWhiteSpace(location));

        var result = UpdateManager.VerifyAuthenticode(location);
        Assert.Equal(UpdateManager.AuthenticodeState.Unsigned, result.State);
    }
}
