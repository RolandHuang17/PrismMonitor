using PrismMonitor.Core.Models;
using PrismMonitor.Core.Utils;
using Xunit;

namespace PrismMonitor.Tests;

public class ProcessAggregatorTests
{
    [Fact]
    public void AggregateByApp_GroupsMultiplePidsAndSumsResources()
    {
        var input = new[]
        {
            new ProcessTelemetry
            {
                Pid = 101,
                Name = "chrome",
                ExecutablePath = @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                CpuPercent = 2.5,
                WorkingSetBytes = 100_000_000,
                PrivateBytes = 80_000_000,
                GpuPercent = 0.5,
                GpuDedicatedBytes = 50_000_000,
                GpuEngineSummary = "Copy",
                DiskReadBps = 1024,
                DiskWriteBps = 512
            },
            new ProcessTelemetry
            {
                Pid = 102,
                Name = "chrome",
                ExecutablePath = @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                CpuPercent = 5.0,
                WorkingSetBytes = 300_000_000,
                PrivateBytes = 240_000_000,
                GpuPercent = 8.0,
                GpuDedicatedBytes = 200_000_000,
                GpuEngineSummary = "3D",
                DiskReadBps = 2048,
                DiskWriteBps = 1024,
                ProxyDownBps = 12345,
                SessionProxyBytes = 99999,
                TopProxyNode = "JP-08"
            },
            new ProcessTelemetry
            {
                Pid = 201,
                Name = "Code",
                ExecutablePath = @"C:\VSCode\Code.exe",
                CpuPercent = 1.2,
                WorkingSetBytes = 400_000_000
            }
        };

        var grouped = ProcessAggregator.AggregateByApp(input);
        Assert.Equal(2, grouped.Count);

        var chrome = grouped.Single(p => p.Name == "chrome");
        Assert.Equal(2, chrome.InstanceCount);
        Assert.Equal(102, chrome.Pid); // highest WorkingSet primary PID
        Assert.Equal(7.5, chrome.CpuPercent);
        Assert.Equal(400_000_000, chrome.WorkingSetBytes);
        Assert.Equal(320_000_000, chrome.PrivateBytes);
        Assert.Equal(8.5, chrome.GpuPercent);
        Assert.Equal(250_000_000, chrome.GpuDedicatedBytes);
        Assert.Equal("3D", chrome.GpuEngineSummary);
        Assert.Equal(3072, chrome.DiskReadBps);
        Assert.Equal(1536, chrome.DiskWriteBps);
        Assert.Equal(4608, chrome.TotalDiskIoBps);
        Assert.Equal(12345, chrome.ProxyDownBps);
        Assert.Equal("JP-08", chrome.TopProxyNode);

        var code = grouped.Single(p => p.Name == "Code");
        Assert.Equal(1, code.InstanceCount);
    }
}
