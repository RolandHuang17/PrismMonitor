using PrismMonitor.Core.Utils;
using Xunit;

namespace PrismMonitor.Tests;

public class AppVersionInfoTests
{
    [Fact]
    public void VersionInfo_IsValidSemVerAndMatchesDisplay()
    {
        Assert.True(Version.TryParse(AppVersionInfo.Version, out var parsed));
        Assert.True(parsed >= new Version(1, 3, 0));
        Assert.Equal($"v{AppVersionInfo.Version}", AppVersionInfo.DisplayVersion);
        Assert.StartsWith("https://github.com/RolandHuang17/PrismMonitor", AppVersionInfo.GitHubUrl);
    }
}
