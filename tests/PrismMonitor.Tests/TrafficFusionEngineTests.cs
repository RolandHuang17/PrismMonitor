using PrismMonitor.Core.Models;
using PrismMonitor.Telemetry.Network;
using Xunit;

namespace PrismMonitor.Tests;

public class TrafficFusionEngineTests
{
    [Fact]
    public void Fuse_SystemProxyMode_ExcludesProxyCoreAndSplitsDirectVsProxy()
    {
        var engine = new TrafficFusionEngine();

        // PID 100 = chrome.exe (10 KB direct via ETW + 50 KB proxy via Mihomo + 2 KB DIRECT via Mihomo)
        // PID 200 = verge-mihomo.exe (52 KB on wire via ETW -> MUST be excluded so not double counted!)
        // PID 300 = steam.exe (30 KB direct via ETW)
        var etwDeltas = new Dictionary<int, (long, long)>
        {
            [100] = (1000, 10000),
            [200] = (2000, 52000),
            [300] = (3000, 30000)
        };

        var mihomoProcDeltas = new Dictionary<string, (long DirectUp, long DirectDown, long ProxyUp, long ProxyDown, string TopNode, int ConnCount, int? Pid, string ProcessPath)>
        {
            [@"c:\chrome.exe"] = (200, 2000, 1500, 50000, "HK-01", 3, 100, @"c:\chrome.exe")
        };

        var result = engine.Fuse(new TrafficFusionInput
        {
            ElapsedSeconds = 1.0,
            EtwAvailable = true,
            EtwPidDeltas = etwDeltas,
            Mihomo = new MihomoPollResult
            {
                Connected = true,
                Version = "v1.19.33",
                IsTunEnabled = false,
                DeltaDirectUpBytes = 200,
                DeltaDirectDownBytes = 2000,
                DeltaProxyUpBytes = 1500,
                DeltaProxyDownBytes = 50000,
                ProcessDeltas = mihomoProcDeltas
            },
            PidResolver = pid => pid switch
            {
                100 => ("chrome", @"c:\chrome.exe"),
                200 => ("verge-mihomo", @"d:\freedom\verge-mihomo.exe"),
                300 => ("steam", @"d:\steam\steam.exe"),
                _ => ("unknown", string.Empty)
            }
        });

        Assert.Equal(1200 + 3000, result.Summary.DirectUpBps);
        Assert.Equal(12000 + 30000, result.Summary.DirectDownBps);
        Assert.Equal(1500, result.Summary.ProxyUpBps);
        Assert.Equal(50000, result.Summary.ProxyDownBps);

        Assert.True(result.ProcessTraffics.TryGetValue(@"c:\chrome.exe", out var chrome));
        Assert.Equal(12000, chrome!.DirectDownBps);
        Assert.Equal(50000, chrome.ProxyDownBps);
        Assert.Equal("HK-01", chrome.TopProxyNode);

        Assert.True(result.ProcessTraffics.TryGetValue(@"d:\steam\steam.exe", out var steam));
        Assert.Equal(30000, steam!.DirectDownBps);
        Assert.Equal(0, steam.ProxyDownBps);

        Assert.False(result.ProcessTraffics.ContainsKey(@"d:\freedom\verge-mihomo.exe"));
    }

    [Fact]
    public void Fuse_TunModeWithEtw_DoesNotDoubleCountMihomoDirect()
    {
        var engine = new TrafficFusionEngine();

        var etwDeltas = new Dictionary<int, (long, long)>
        {
            [100] = (0, 20000) // ETW already observed direct non-FakeIP download
        };

        var mihomoProcDeltas = new Dictionary<string, (long DirectUp, long DirectDown, long ProxyUp, long ProxyDown, string TopNode, int ConnCount, int? Pid, string ProcessPath)>
        {
            [@"c:\chrome.exe"] = (0, 20000, 0, 40000, "JP-01", 2, 100, @"c:\chrome.exe")
        };

        var result = engine.Fuse(new TrafficFusionInput
        {
            ElapsedSeconds = 1.0,
            EtwAvailable = true,
            EtwPidDeltas = etwDeltas,
            Mihomo = new MihomoPollResult
            {
                Connected = true,
                IsTunEnabled = true,
                DeltaDirectDownBytes = 20000,
                DeltaProxyDownBytes = 40000,
                ProcessDeltas = mihomoProcDeltas
            },
            PidResolver = _ => ("chrome", @"c:\chrome.exe")
        });

        Assert.Equal(20000, result.Summary.DirectDownBps);
        Assert.Equal(40000, result.Summary.ProxyDownBps);
    }

    [Fact]
    public void Fuse_NonAdminFallback_UsesNicMinusMihomoForDirectTotal()
    {
        var engine = new TrafficFusionEngine();

        var mihomoProcDeltas = new Dictionary<string, (long DirectUp, long DirectDown, long ProxyUp, long ProxyDown, string TopNode, int ConnCount, int? Pid, string ProcessPath)>
        {
            [@"c:\chrome.exe"] = (0, 5000, 0, 30000, "SG-01", 1, 100, @"c:\chrome.exe")
        };

        var result = engine.Fuse(new TrafficFusionInput
        {
            ElapsedSeconds = 1.0,
            EtwAvailable = false,
            NicTotalUpDeltaBytes = 1000,
            NicTotalDownDeltaBytes = 100000,
            Mihomo = new MihomoPollResult
            {
                Connected = true,
                DeltaDirectDownBytes = 5000,
                DeltaProxyDownBytes = 30000,
                ProcessDeltas = mihomoProcDeltas
            }
        });

        Assert.Equal(70000, result.Summary.DirectDownBps);
        Assert.Equal(30000, result.Summary.ProxyDownBps);
        Assert.Equal(100000, result.Summary.TotalDownBps);
    }
}
