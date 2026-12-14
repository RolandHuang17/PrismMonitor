using System.Globalization;

namespace PrismMonitor.Core.Utils;

public static class Formatters
{
    public static string FormatSpeed(double bytesPerSec)
    {
        if (double.IsNaN(bytesPerSec) || double.IsInfinity(bytesPerSec) || bytesPerSec < 0)
            bytesPerSec = 0;

        if (bytesPerSec < 1024)
            return $"{bytesPerSec:0} B/s";
        if (bytesPerSec < 1024 * 1024)
            return $"{bytesPerSec / 1024.0:0.0} KB/s";
        if (bytesPerSec < 1024 * 1024 * 1024)
            return $"{bytesPerSec / (1024.0 * 1024.0):0.00} MB/s";
        return $"{bytesPerSec / (1024.0 * 1024.0 * 1024.0):0.00} GB/s";
    }

    public static string FormatSpeedCompact(double bytesPerSec)
    {
        if (double.IsNaN(bytesPerSec) || double.IsInfinity(bytesPerSec) || bytesPerSec < 0)
            bytesPerSec = 0;

        if (bytesPerSec < 1024)
            return $"{bytesPerSec:0}B";
        if (bytesPerSec < 1024 * 1024)
        {
            var kb = bytesPerSec / 1024.0;
            return kb >= 100 ? $"{kb:0}K" : $"{kb:0.0}K";
        }
        if (bytesPerSec < 1024 * 1024 * 1024)
        {
            var mb = bytesPerSec / (1024.0 * 1024.0);
            return mb >= 100 ? $"{mb:0}M" : $"{mb:0.0}M";
        }
        return $"{bytesPerSec / (1024.0 * 1024.0 * 1024.0):0.0}G";
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0) bytes = 0;
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024L * 1024) return $"{bytes / 1024.0:0.0} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):0.0} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):0.00} GB";
    }

    public static string FormatTemp(double? tempC)
    {
        return tempC.HasValue && tempC.Value > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{tempC.Value:0}°C")
            : "--°C";
    }

    public static string FormatPercent(double percent)
    {
        if (double.IsNaN(percent) || percent < 0) percent = 0;
        if (percent > 100) percent = 100;
        return string.Create(CultureInfo.InvariantCulture, $"{percent:0}%");
    }

    public static string FormatFps(double fps, bool isActive)
    {
        if (!isActive || fps <= 0) return "-- FPS";
        return string.Create(CultureInfo.InvariantCulture, $"{fps:0} FPS");
    }
}
