using PrismMonitor.Core.Utils;
using Xunit;

namespace PrismMonitor.Tests;

public class AppVersionInfoTests
{
    [Fact]
    public void VersionInfo_MatchesExpectedV120()
    {
        Assert.Equal("1.2.0", AppVersionInfo.Version);
        Assert.Equal("v1.2.0", AppVersionInfo.DisplayVersion);
        Assert.StartsWith("https://github.com/RolandHuang17/PrismMonitor", AppVersionInfo.GitHubUrl);
    }
}
