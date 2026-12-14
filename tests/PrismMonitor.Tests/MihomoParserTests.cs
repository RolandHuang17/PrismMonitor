using PrismMonitor.Core.Models;
using PrismMonitor.Telemetry.Network;
using Xunit;

namespace PrismMonitor.Tests;

public class MihomoParserTests
{
    [Theory]
    [InlineData(new[] { "DIRECT" }, TrafficRouteKind.Direct, "DIRECT")]
    [InlineData(new[] { "DIRECT", "Proxy" }, TrafficRouteKind.Direct, "DIRECT")]
    [InlineData(new[] { "REJECT", "AdBlock" }, TrafficRouteKind.Reject, "REJECT")]
    [InlineData(new[] { "HK-01", "Proxy", "GLOBAL" }, TrafficRouteKind.Proxy, "HK-01")]
    [InlineData(new[] { "GLOBAL", "JP-Edge" }, TrafficRouteKind.Proxy, "JP-Edge")]
    public void ClassifyRoute_IdentifiesDirectProxyAndReject(string[] chains, TrafficRouteKind expectedKind, string expectedNode)
    {
        var (kind, node) = MihomoPipeClient.ClassifyRoute(chains);
        Assert.Equal(expectedKind, kind);
        Assert.Equal(expectedNode, node);
    }

    [Fact]
    public void ParseConnectionsJson_SeedsBaselineOnFirstPollAndTracksSubsequentDeltas()
    {
        using var client = new MihomoPipeClient();
        var now = new DateTimeOffset(2026, 12, 15, 3, 25, 0, TimeSpan.Zero);

        string tick1 = """
        {
          "connections": [
            {
              "id": "conn-1",
              "start": "2026-12-15T03:10:00Z",
              "upload": 1000,
              "download": 5000,
              "chains": ["HK-01", "Proxy"],
              "rule": "DomainSuffix",
              "rulePayload": "google.com",
              "metadata": {
                "network": "tcp",
                "sourcePort": "50123",
                "destinationIP": "142.250.1.1",
                "destinationPort": "443",
                "host": "www.google.com",
                "process": "chrome.exe",
                "processPath": "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe"
              }
            }
          ]
        }
        """;

        // First poll seeds baseline -> 0 fake spike!
        var r1 = client.ParseConnectionsJson(tick1, 1.0, null, null, "v1.19.33", false, utcNowOverride: now);
        Assert.True(r1.Connected);
        Assert.Single(r1.Connections);
        Assert.Equal(0, r1.DeltaProxyUpBytes);
        Assert.Equal(0, r1.DeltaProxyDownBytes);

        // Tick 2: conn-1 grows by +500 up / +2500 down; conn-short started 1s ago; conn-old started 60s ago
        string tick2 = """
        {
          "connections": [
            {
              "id": "conn-1",
              "start": "2026-12-15T03:10:00Z",
              "upload": 1500,
              "download": 7500,
              "chains": ["HK-01", "Proxy"],
              "rule": "DomainSuffix",
              "rulePayload": "google.com",
              "metadata": {
                "network": "tcp",
                "sourcePort": "50123",
                "destinationIP": "142.250.1.1",
                "destinationPort": "443",
                "host": "www.google.com",
                "process": "chrome.exe",
                "processPath": "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe"
              }
            },
            {
              "id": "conn-short",
              "start": "2026-12-15T03:25:00Z",
              "upload": 200,
              "download": 800,
              "chains": ["DIRECT"],
              "rule": "GeoIP",
              "rulePayload": "CN",
              "metadata": {
                "network": "tcp",
                "sourcePort": "50124",
                "destinationIP": "110.242.68.66",
                "destinationPort": "443",
                "host": "www.baidu.com",
                "process": "chrome.exe",
                "processPath": "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe"
              }
            },
            {
              "id": "conn-old-missed",
              "start": "2026-12-15T03:24:00Z",
              "upload": 9000,
              "download": 99000,
              "chains": ["HK-01", "Proxy"],
              "rule": "Match",
              "metadata": {
                "network": "tcp",
                "sourcePort": "50125",
                "destinationIP": "1.1.1.1",
                "destinationPort": "443",
                "host": "example.com",
                "process": "chrome.exe",
                "processPath": "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe"
              }
            }
          ]
        }
        """;

        var r2 = client.ParseConnectionsJson(tick2, 1.0, null, null, "v1.19.33", false, utcNowOverride: now.AddSeconds(1));
        Assert.Equal(3, r2.Connections.Count);
        Assert.Equal(500, r2.DeltaProxyUpBytes);
        Assert.Equal(2500, r2.DeltaProxyDownBytes);
        Assert.Equal(200, r2.DeltaDirectUpBytes);
        Assert.Equal(800, r2.DeltaDirectDownBytes);
    }
}
