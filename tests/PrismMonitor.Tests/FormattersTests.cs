using PrismMonitor.Core.Utils;
using Xunit;

namespace PrismMonitor.Tests;

public class FormattersTests
{
    [Fact]
    public void FormatSpeed_HandlesUnitsProperly()
    {
        Assert.Equal("0 B/s", Formatters.FormatSpeed(0));
        Assert.Equal("512 B/s", Formatters.FormatSpeed(512));
        Assert.Equal("1.5 KB/s", Formatters.FormatSpeed(1536));
        Assert.Equal("2.50 MB/s", Formatters.FormatSpeed(2.5 * 1024 * 1024));
    }

    [Fact]
    public void FormatBytes_HandlesUnitsProperly()
    {
        Assert.Equal("0 B", Formatters.FormatBytes(0));
        Assert.Equal("10.0 KB", Formatters.FormatBytes(10240));
        Assert.Equal("1.50 GB", Formatters.FormatBytes((long)(1.5 * 1024 * 1024 * 1024)));
    }

    [Fact]
    public void FormatTemp_HandlesNullAndValid()
    {
        Assert.Equal("--°C", Formatters.FormatTemp(null));
        Assert.Equal("--°C", Formatters.FormatTemp(0));
        Assert.Equal("48°C", Formatters.FormatTemp(47.8));
    }
}
