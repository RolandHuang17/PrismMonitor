using System.Text;
using PrismMonitor.Core.Services;
using Xunit;

namespace PrismMonitor.Tests;

public class TrafficLedgerAnalyticsTests
{
    [Fact]
    public void GetDailySeries_AndNodeBreakdown_AndExportCsv_WorkCorrectly()
    {
        var ledgerPath = Path.Combine(Path.GetTempPath(), $"prism_analytics_{Guid.NewGuid():N}.json");
        var csvPath = Path.Combine(Path.GetTempPath(), $"prism_export_{Guid.NewGuid():N}.csv");
        try
        {
            var day1 = new DateTime(2026, 12, 13, 12, 0, 0);
            var day3 = new DateTime(2026, 12, 15, 12, 0, 0);

            using var store = new TrafficLedgerStore(ledgerPath);
            store.RecordDeltas(day1, 100, 900, 0, 0, new[]
            {
                ("steam", @"C:\Steam\steam.exe", 100L, 900L, 0L, 0L, string.Empty)
            });

            store.RecordDeltas(day3, 200, 800, 500, 3500, new[]
            {
                ("chrome, \"work\"", @"C:\Chrome\chrome.exe", 200L, 800L, 400L, 2600L, "HK-01"),
                ("code", @"C:\VSCode\Code.exe", 0L, 0L, 100L, 900L, "JP-02")
            });

            var series = store.GetDailySeries(day3, 3);
            Assert.Equal(3, series.Count);
            Assert.Equal("2026-12-13", series[0].DateKey);
            Assert.Equal(1000, series[0].DirectBytes);
            Assert.Equal(0, series[0].ProxyBytes);
            Assert.Equal("2026-12-14", series[1].DateKey);
            Assert.Equal(0, series[1].DirectBytes);
            Assert.Equal("2026-12-15", series[2].DateKey);
            Assert.Equal(1000, series[2].DirectBytes);
            Assert.Equal(4000, series[2].ProxyBytes);

            var nodesToday = store.GetNodeBreakdown(day3, 1);
            Assert.Equal(3, nodesToday.Count);
            Assert.Equal("HK-01", nodesToday[0].NodeName);
            Assert.Equal(3000, nodesToday[0].Bytes);
            Assert.Equal(60.0, nodesToday[0].SharePercent);
            Assert.False(nodesToday[0].IsDirect);

            var directNode = nodesToday.Single(n => n.NodeName == "DIRECT");
            Assert.True(directNode.IsDirect);
            Assert.Equal(1000, directNode.Bytes);
            Assert.Equal(20.0, directNode.SharePercent);

            store.ExportCsv(day3, 1, csvPath);
            var rawBytes = File.ReadAllBytes(csvPath);
            Assert.True(rawBytes.Length > 3);
            Assert.Equal(0xEF, rawBytes[0]);
            Assert.Equal(0xBB, rawBytes[1]);
            Assert.Equal(0xBF, rawBytes[2]);

            var csvText = File.ReadAllText(csvPath, Encoding.UTF8);
            Assert.Contains("AppName,DirectDownBytes,DirectUpBytes", csvText);
            Assert.Contains("\"chrome, \"\"work\"\"\"", csvText);
            Assert.Contains("HK-01", csvText);
        }
        finally
        {
            if (File.Exists(ledgerPath)) File.Delete(ledgerPath);
            if (File.Exists(csvPath)) File.Delete(csvPath);
        }
    }
}
