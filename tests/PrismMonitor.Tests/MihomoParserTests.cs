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
    public void ParseConnectionsJson_ComputesDeltasAndAggregatesByProcess()
    {
        using var client = new MihomoPipeClient();

        string tick1 = """
        {
          "connections": [
            {
              "id": "conn-1",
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
            },
            {
              "id": "conn-2",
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
            }
          ]
        }
        """;

        var r1 = client.ParseConnectionsJson(tick1, 1.0, null, null, "v1.19.33", false);
        Assert.True(r1.Connected);
        Assert.Equal(2, r1.Connections.Count);
        Assert.Equal(1000, r1.DeltaProxyUpBytes);
        Assert.Equal(5000, r1.DeltaProxyDownBytes);
        Assert.Equal(200, r1.DeltaDirectUpBytes);
        Assert.Equal(800, r1.DeltaDirectDownBytes);

        // Tick 2: conn-1 grows by +500 up / +2500 down; conn-2 closed
        string tick2 = """
        {
          "connections": [
            {
              "id": "conn-1",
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
            }
          ]
        }
        """;

        var r2 = client.ParseConnectionsJson(tick2, 1.0, null, null, "v1.19.33", false);
        Assert.Single(r2.Connections);
        Assert.Equal(500, r2.DeltaProxyUpBytes);
        Assert.Equal(2500, r2.DeltaProxyDownBytes);
        Assert.Equal(0, r2.DeltaDirectUpBytes);
        Assert.Equal(0, r2.DeltaDirectDownBytes);
    }
}
