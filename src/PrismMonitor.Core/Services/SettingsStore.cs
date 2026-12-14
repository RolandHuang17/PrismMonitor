using System.Text.Json;

namespace PrismMonitor.Core.Models;

public enum AppThemeMode
{
    DarkGlass,
    LightGlass,
    System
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
    public double PillOpacity { get; set; } = 0.90;

    public TaskbarAlignmentMode TaskbarAlignment { get; set; } = TaskbarAlignmentMode.TrayLeft;
    public int RefreshIntervalMs { get; set; } = 1000;
    public string MihomoEndpointOverride { get; set; } = string.Empty;
    public string MihomoSecretOverride { get; set; } = string.Empty;
    public bool AutoStartElevated { get; set; } = false;
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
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
