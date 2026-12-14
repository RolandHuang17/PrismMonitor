using PrismMonitor.Telemetry.Graphics;
using Xunit;

namespace PrismMonitor.Tests;

public class FpsWindowCalculatorTests
{
    [Fact]
    public void Compute_Steady60Fps_ReturnsAccurateFpsAndFrametime()
    {
        var calc = new FpsWindowCalculator(2.0);
        double dt = 1.0 / 60.0;
        for (int i = 0; i <= 90; i++)
        {
            calc.RecordFrame(1234, i * dt);
        }

        var m = calc.Compute(1234, 90 * dt);
        Assert.True(m.IsActive);
        Assert.InRange(m.CurrentFps, 59.5, 60.5);
        Assert.InRange(m.OnePercentLowFps, 59.0, 60.5);
        Assert.InRange(m.FrameTimeMs, 16.4, 16.9);
    }

    [Fact]
    public void Compute_WithStutterSpike_LowersOnePercentLow()
    {
        var calc = new FpsWindowCalculator(2.0);
        double t = 0;
        for (int i = 0; i < 100; i++)
        {
            calc.RecordFrame(99, t);
            t += (i == 50) ? 0.050 : 0.00833;
        }

        var m = calc.Compute(99, t);
        Assert.True(m.IsActive);
        Assert.True(m.CurrentFps > 90);
        Assert.InRange(m.OnePercentLowFps, 18.0, 22.0);
    }

    [Fact]
    public void Compute_StaleProcess_MarksInactive()
    {
        var calc = new FpsWindowCalculator(2.0);
        calc.RecordFrame(55, 1.0);
        calc.RecordFrame(55, 1.016);

        var m = calc.Compute(55, 2.5);
        Assert.False(m.IsActive);
    }

    [Fact]
    public void RecordFrame_FiltersSubHalfMsDuplicateBursts()
    {
        var calc = new FpsWindowCalculator(2.0);
        double dt = 1.0 / 60.0;
        for (int i = 0; i <= 60; i++)
        {
            double t = i * dt;
            calc.RecordFrame(200, t);
            // Duplicate multi-swapchain present 0.1ms later should be ignored
            calc.RecordFrame(200, t + 0.0001);
        }

        var m = calc.Compute(200, 1.0);
        Assert.True(m.IsActive);
        Assert.InRange(m.CurrentFps, 59.0, 61.0);
    }

    [Fact]
    public void ComputeForForegroundApp_IgnoresUnrelatedBackgroundTrayAppsAndMatchesSiblingPid()
    {
        var calc = new FpsWindowCalculator(2.0);
        double dt = 1.0 / 120.0;
        for (int i = 0; i <= 60; i++)
        {
            // Background LogiOptionsMgr rendering fast
            calc.RecordFrame(300, i * dt);
            // Chrome GPU child process rendering 60fps
            if (i % 2 == 0)
                calc.RecordFrame(401, i * dt);
        }

        string Resolve(int pid) => pid switch
        {
            300 => "LogiOptionsMgr",
            400 => "chrome",
            401 => "chrome.exe",
            500 => "notepad",
            _ => string.Empty
        };

        // Foreground notepad (idle) must NOT pick up LogiOptionsMgr!
        var (_, notepadFps) = calc.ComputeForForegroundApp(500, "notepad", Resolve, 0.5);
        Assert.False(notepadFps.IsActive);

        // Foreground LogiOptionsMgr itself is ignored desktop shell/tray app
        var (_, logiFps) = calc.ComputeForForegroundApp(300, "LogiOptionsMgr", Resolve, 0.5);
        Assert.False(logiFps.IsActive);

        // Foreground chrome main window PID 400 finds sibling GPU PID 401
        var (matchedPid, chromeFps) = calc.ComputeForForegroundApp(400, "chrome", Resolve, 0.5);
        Assert.True(chromeFps.IsActive);
        Assert.Equal(401, matchedPid);
        Assert.InRange(chromeFps.CurrentFps, 58.0, 62.0);
    }
}
