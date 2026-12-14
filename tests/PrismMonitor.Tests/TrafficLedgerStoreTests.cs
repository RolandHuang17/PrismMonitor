using PrismMonitor.Core.Services;
using Xunit;

namespace PrismMonitor.Tests;

public class TrafficLedgerStoreTests
{
    [Fact]
    public void RecordFlushReloadAndReset_WorksAcrossDays()
    {
        var path = Path.Combine(Path.GetTempPath(), $"prism_ledger_test_{Guid.NewGuid():N}.json");
        try
        {
            var day1 = new DateTime(2026, 12, 14, 15, 0, 0);
            var day2 = new DateTime(2026, 12, 15, 3, 20, 0);

            using (var store = new TrafficLedgerStore(path))
            {
                store.RecordDeltas(day1, 100, 1000, 200, 2000, new[]
                {
                    ("chrome.exe", @"C:\chrome.exe", 100L, 1000L, 200L, 2000L, "JP-01")
                });
                store.RecordDeltas(day2, 50, 500, 300, 3000, new[]
                {
                    ("chrome", @"C:\chrome.exe", 50L, 500L, 300L, 3000L, "JP-02")
                });
                store.FlushNow();
            }

            using (var reloaded = new TrafficLedgerStore(path))
            {
                var today = reloaded.GetSummary(day2, 1);
                Assert.Equal(550, today.TotalDirectBytes);
                Assert.Equal(3300, today.TotalProxyBytes);
                Assert.Single(today.Apps);
                Assert.Equal("JP-02", today.Apps[0].LastProxyNode);

                var week = reloaded.GetSummary(day2, 7);
                Assert.Equal(1650, week.TotalDirectBytes);
                Assert.Equal(5500, week.TotalProxyBytes);
                Assert.Single(week.Apps);

                reloaded.ResetToday(day2);
                var afterReset = reloaded.GetSummary(day2, 1);
                Assert.Equal(0, afterReset.TotalDirectBytes);
                Assert.Equal(0, afterReset.TotalProxyBytes);

                var weekAfterReset = reloaded.GetSummary(day2, 7);
                Assert.Equal(1100, weekAfterReset.TotalDirectBytes);
            }
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
