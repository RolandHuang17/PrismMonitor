using System.Text.Json;
using System.Text.Json.Serialization;

namespace PrismMonitor.Core.Models;

public enum AppThemeMode
{
    DarkGlass,
    LightGlass,
    NordFrost,
    CyberMidnight,
    System
}

public enum GameHudCornerMode
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
    Custom
}

public enum TaskbarAlignmentMode
{
    TrayLeft,
    TaskbarLeft
}

public sealed class AppSettings
{
    public AppThemeMode Theme { get; set; } = AppThemeMode.DarkGlass;
    public bool ShowFloatingPill { get; set; } = true;
    public bool ShowTaskbarWidget { get; set; } = true;

    public double PillLeft { get; set; } = double.NaN;
    public double PillTop { get; set; } = 16;
    public bool PillLocked { get; set; } = false;
    public bool PillClickThrough { get; set; } = false;
    public bool PillAutoHideOnEdge { get; set; } = false;
    public bool PillCompactMode { get; set; } = false;
    public double PillOpacity { get; set; } = 0.90;

    public TaskbarAlignmentMode TaskbarAlignment { get; set; } = TaskbarAlignmentMode.TrayLeft;
    public int TaskbarOffsetX { get; set; } = 0;
    public bool TbShowNetwork { get; set; } = true;
    public bool TbShowCpu { get; set; } = true;
    public bool TbShowGpu { get; set; } = true;
    public bool TbShowRam { get; set; } = true;
    public bool TbShowDiskOrFps { get; set; } = true;
    public bool GroupProcessesByApp { get; set; } = true;
    public bool ShowGameHud { get; set; } = false;
    public bool DashboardPinned { get; set; } = false;
    public GameHudCornerMode GameHudCorner { get; set; } = GameHudCornerMode.TopLeft;
    public double GameHudOpacity { get; set; } = 0.90;
    public bool GameHudShowGraph { get; set; } = true;
    public double GameHudLeft { get; set; } = 18;
    public double GameHudTop { get; set; } = 18;

    public int RefreshIntervalMs { get; set; } = 1000;
    public string PreferredNetworkAdapter { get; set; } = string.Empty;
    public bool EnableLatencyProbe { get; set; } = true;
    public string MihomoEndpointOverride { get; set; } = string.Empty;
    public string MihomoSecretOverride { get; set; } = string.Empty;
    public bool AutoStartElevated { get; set; } = false;

    public bool EnableAlerts { get; set; } = true;
    public double CpuTempAlertC { get; set; } = 88;
    public double GpuTempAlertC { get; set; } = 85;
    public double RamAlertPercent { get; set; } = 90;
    public int DailyProxyQuotaMB { get; set; } = 0;
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    public string SettingsFilePath { get; }

    public SettingsStore(string? customPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customPath))
        {
            SettingsFilePath = customPath;
        }
        else
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            SettingsFilePath = Path.Combine(appData, "PrismMonitor", "settings.json");
        }
    }

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                var json = File.ReadAllText(SettingsFilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded != null)
                {
                    loaded.RefreshIntervalMs = Math.Clamp(loaded.RefreshIntervalMs, 500, 5000);
                    loaded.PillOpacity = Math.Clamp(loaded.PillOpacity, 0.35, 1.0);
                    loaded.GameHudOpacity = Math.Clamp(loaded.GameHudOpacity, 0.40, 1.0);
                    loaded.TaskbarOffsetX = Math.Clamp(loaded.TaskbarOffsetX, -400, 400);
                    loaded.CpuTempAlertC = Math.Clamp(loaded.CpuTempAlertC, 60, 105);
                    loaded.GpuTempAlertC = Math.Clamp(loaded.GpuTempAlertC, 60, 105);
                    loaded.RamAlertPercent = Math.Clamp(loaded.RamAlertPercent, 60, 99);
                    loaded.DailyProxyQuotaMB = Math.Clamp(loaded.DailyProxyQuotaMB, 0, 1_048_576);
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to defaults if corrupted
        }

        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        try
        {
            var dir = Path.GetDirectoryName(SettingsFilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(SettingsFilePath, json);
        }
        catch
        {
            // Ignore write errors
        }
    }
}
