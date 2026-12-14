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
            // Inject a 50ms stutter at frame 50 (20 FPS dip)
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
}
