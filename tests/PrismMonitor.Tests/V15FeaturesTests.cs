using PrismMonitor.Core.Models;
using PrismMonitor.Core.Services;
using PrismMonitor.Telemetry.Graphics;
using PrismMonitor.Telemetry.Processes;
using Xunit;

namespace PrismMonitor.Tests;

public class V15FeaturesTests
{
    [Fact]
    public void FpsCalculator_ComputesZeroPointOnePercentLow_WithSingleSevereStutter()
    {
        var calc = new FpsWindowCalculator(2.0);
        double t = 0;
        // 120 frames at 120fps (~8.33ms), with 1 severe 80ms stutter
        for (int i = 0; i < 120; i++)
        {
            calc.RecordFrame(77, t);
            t += (i == 60) ? 0.080 : 0.00833;
        }

        var m = calc.Compute(77, t);
        Assert.True(m.IsActive);
        Assert.True(m.OnePercentLowFps <= m.CurrentFps);
        Assert.True(m.ZeroPointOnePercentLowFps <= m.OnePercentLowFps);
        Assert.InRange(m.ZeroPointOnePercentLowFps, 11.0, 14.0); // ~12.5 FPS for 80ms worst frame
    }

    [Fact]
    public void MemoryCleaner_IsSafeToTrim_SkipsForegroundSelfAndSystemProcesses()
    {
        Assert.False(MemoryCleanerService.IsSafeToTrim(0, "Idle", 1000, 2000));
        Assert.False(MemoryCleanerService.IsSafeToTrim(4, "System", 1000, 2000));
        Assert.False(MemoryCleanerService.IsSafeToTrim(1000, "MyApp", 1000, 2000));
        Assert.False(MemoryCleanerService.IsSafeToTrim(2000, "chrome", 1000, 2000)); // foreground app protected
        Assert.False(MemoryCleanerService.IsSafeToTrim(500, "dwm.exe", 1000, 2000));
        Assert.False(MemoryCleanerService.IsSafeToTrim(501, "csrss", 1000, 2000));
        Assert.False(MemoryCleanerService.IsSafeToTrim(502, "Memory Compression", 1000, 2000));

        Assert.True(MemoryCleanerService.IsSafeToTrim(3456, "notepad.exe", 1000, 2000));
        Assert.True(MemoryCleanerService.IsSafeToTrim(3457, "Code", 1000, 2000));
    }

    [Fact]
    public void SettingsStore_RoundTripsV15ThemesHudAndPillOptions()
    {
        var path = Path.Combine(Path.GetTempPath(), $"prism_settings_v15_{Guid.NewGuid():N}.json");
        try
        {
            var store = new SettingsStore(path);
            var cfg = new AppSettings
            {
                Theme = AppThemeMode.CyberMidnight,
                PillAutoHideOnEdge = true,
                PillCompactMode = true,
                PillOpacity = 0.75,
                GameHudCorner = GameHudCornerMode.BottomRight,
                GameHudOpacity = 0.85,
                GameHudShowGraph = false,
                PreferredNetworkAdapter = "WLAN",
                EnableLatencyProbe = false
            };
            store.Save(cfg);

            var loaded = store.Load();
            Assert.Equal(AppThemeMode.CyberMidnight, loaded.Theme);
            Assert.True(loaded.PillAutoHideOnEdge);
            Assert.True(loaded.PillCompactMode);
            Assert.Equal(0.75, loaded.PillOpacity);
            Assert.Equal(GameHudCornerMode.BottomRight, loaded.GameHudCorner);
            Assert.Equal(0.85, loaded.GameHudOpacity);
            Assert.False(loaded.GameHudShowGraph);
            Assert.Equal("WLAN", loaded.PreferredNetworkAdapter);
            Assert.False(loaded.EnableLatencyProbe);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void SettingsStore_RoundTripsTaskbarVisualStyle()
    {
        var defaults = new AppSettings();
        Assert.Equal(TaskbarVisualStyle.ModernBars, defaults.TaskbarStyle);

        var path = Path.Combine(Path.GetTempPath(), $"prism_settings_v19_{Guid.NewGuid():N}.json");
        try
        {
            var store = new SettingsStore(path);
            foreach (var style in new[] { TaskbarVisualStyle.CompactMinimal, TaskbarVisualStyle.NetFocus, TaskbarVisualStyle.ModernBars })
            {
                store.Save(new AppSettings { TaskbarStyle = style });
                var loaded = store.Load();
                Assert.Equal(style, loaded.TaskbarStyle);
            }
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
