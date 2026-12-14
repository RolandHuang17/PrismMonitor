using System.Text.Json;
using PrismMonitor.Core.Models;

namespace PrismMonitor.Core.Services;

public sealed class TrafficLedgerStore : IDisposable
{
    private const int RetentionDays = 14;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly object _lock = new();
    private TrafficLedgerDocument _doc = new();
    private DateTime _lastFlushUtc = DateTime.UtcNow;
    private bool _dirty;

    public string LedgerFilePath { get; }

    public TrafficLedgerStore(string? customPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customPath))
        {
            LedgerFilePath = customPath;
        }
        else
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            LedgerFilePath = Path.Combine(appData, "PrismMonitor", "traffic-ledger.json");
        }

        Load();
    }

    public void RecordDeltas(
        DateTime localNow,
        long totalDirectUp,
        long totalDirectDown,
        long totalProxyUp,
        long totalProxyDown,
        IEnumerable<(string AppName, string ExecutablePath, long DirectUp, long DirectDown, long ProxyUp, long ProxyDown, string TopNode)> perAppDeltas)
    {
        lock (_lock)
        {
            string key = localNow.ToString("yyyy-MM-dd");
            if (!_doc.Days.TryGetValue(key, out var day))
            {
                day = new DailyTrafficRecord { DateKey = key };
                _doc.Days[key] = day;
                PruneOldDays(localNow);
            }

            if (totalDirectUp > 0) day.TotalDirectUpBytes += totalDirectUp;
            if (totalDirectDown > 0) day.TotalDirectDownBytes += totalDirectDown;
            if (totalProxyUp > 0) day.TotalProxyUpBytes += totalProxyUp;
            if (totalProxyDown > 0) day.TotalProxyDownBytes += totalProxyDown;

            foreach (var app in perAppDeltas)
            {
                if (app.DirectUp <= 0 && app.DirectDown <= 0 && app.ProxyUp <= 0 && app.ProxyDown <= 0)
                    continue;

                string appKey = NormalizeAppKey(app.AppName);
                if (string.IsNullOrEmpty(appKey)) continue;

                if (!day.Apps.TryGetValue(appKey, out var entry))
                {
                    entry = new AppTrafficEntry
                    {
                        AppName = CleanDisplayName(app.AppName),
                        ExecutablePath = app.ExecutablePath
                    };
                    day.Apps[appKey] = entry;
                }

                if (string.IsNullOrEmpty(entry.ExecutablePath) && !string.IsNullOrEmpty(app.ExecutablePath))
                    entry.ExecutablePath = app.ExecutablePath;

                entry.DirectUpBytes += Math.Max(0, app.DirectUp);
                entry.DirectDownBytes += Math.Max(0, app.DirectDown);
                entry.ProxyUpBytes += Math.Max(0, app.ProxyUp);
                entry.ProxyDownBytes += Math.Max(0, app.ProxyDown);
                if (!string.IsNullOrWhiteSpace(app.TopNode))
                    entry.LastProxyNode = app.TopNode;
            }

            if (totalDirectUp > 0 || totalDirectDown > 0 || totalProxyUp > 0 || totalProxyDown > 0)
            {
                _dirty = true;
            }

            if (_dirty && DateTime.UtcNow - _lastFlushUtc > TimeSpan.FromSeconds(60))
            {
                SaveInternal();
            }
        }
    }

    public TrafficLedgerSummary GetSummary(DateTime localNow, int days = 1)
    {
        days = Math.Clamp(days, 1, RetentionDays);
        lock (_lock)
        {
            long dUp = 0, dDown = 0, pUp = 0, pDown = 0;
            var mergedApps = new Dictionary<string, AppTrafficEntry>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < days; i++)
            {
                string key = localNow.AddDays(-i).ToString("yyyy-MM-dd");
                if (!_doc.Days.TryGetValue(key, out var day)) continue;

                dUp += day.TotalDirectUpBytes;
                dDown += day.TotalDirectDownBytes;
                pUp += day.TotalProxyUpBytes;
                pDown += day.TotalProxyDownBytes;

                foreach (var kv in day.Apps)
                {
                    if (!mergedApps.TryGetValue(kv.Key, out var m))
                    {
                        m = new AppTrafficEntry
                        {
                            AppName = kv.Value.AppName,
                            ExecutablePath = kv.Value.ExecutablePath,
                            LastProxyNode = kv.Value.LastProxyNode
                        };
                        mergedApps[kv.Key] = m;
                    }

                    m.DirectUpBytes += kv.Value.DirectUpBytes;
                    m.DirectDownBytes += kv.Value.DirectDownBytes;
                    m.ProxyUpBytes += kv.Value.ProxyUpBytes;
                    m.ProxyDownBytes += kv.Value.ProxyDownBytes;
                    if (string.IsNullOrEmpty(m.ExecutablePath) && !string.IsNullOrEmpty(kv.Value.ExecutablePath))
                        m.ExecutablePath = kv.Value.ExecutablePath;
                    if (!string.IsNullOrEmpty(kv.Value.LastProxyNode))
                        m.LastProxyNode = kv.Value.LastProxyNode;
                }
            }

            var list = mergedApps.Values
                .Select(a => new AppLedgerSummaryItem
                {
                    AppName = a.AppName,
                    ExecutablePath = a.ExecutablePath,
                    DirectUpBytes = a.DirectUpBytes,
                    DirectDownBytes = a.DirectDownBytes,
                    ProxyUpBytes = a.ProxyUpBytes,
                    ProxyDownBytes = a.ProxyDownBytes,
                    LastProxyNode = a.LastProxyNode
                })
                .OrderByDescending(a => a.TotalBytes)
                .ToList();

            return new TrafficLedgerSummary
            {
                TotalDirectUpBytes = dUp,
                TotalDirectDownBytes = dDown,
                TotalProxyUpBytes = pUp,
                TotalProxyDownBytes = pDown,
                Apps = list
            };
        }
    }

    public void ResetToday(DateTime localNow)
    {
        lock (_lock)
        {
            string key = localNow.ToString("yyyy-MM-dd");
            _doc.Days.Remove(key);
            _dirty = true;
            SaveInternal();
        }
    }

    public void FlushNow()
    {
        lock (_lock)
        {
            if (_dirty) SaveInternal();
        }
    }

    private void PruneOldDays(DateTime localNow)
    {
        var cutoff = localNow.Date.AddDays(-(RetentionDays - 1));
        foreach (var k in _doc.Days.Keys.ToArray())
        {
            if (DateTime.TryParse(k, out var dt) && dt.Date < cutoff)
            {
                _doc.Days.Remove(k);
            }
        }
    }

    private void Load()
    {
        lock (_lock)
        {
            try
            {
                if (!File.Exists(LedgerFilePath)) return;
                var json = File.ReadAllText(LedgerFilePath);
                var loaded = JsonSerializer.Deserialize<TrafficLedgerDocument>(json, JsonOptions);
                if (loaded != null)
                {
                    _doc = loaded;
                    PruneOldDays(DateTime.Now);
                }
            }
            catch
            {
                _doc = new TrafficLedgerDocument();
            }
        }
    }

    private void SaveInternal()
    {
        try
        {
            var dir = Path.GetDirectoryName(LedgerFilePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var tmp = LedgerFilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_doc, JsonOptions));
            File.Move(tmp, LedgerFilePath, overwrite: true);
            _dirty = false;
            _lastFlushUtc = DateTime.UtcNow;
        }
        catch
        {
            // Ignore transient IO failure
        }
    }

    private static string NormalizeAppKey(string name)
    {
        var n = (name ?? string.Empty).Trim();
        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            n = n[..^4];
        return n.ToLowerInvariant();
    }

    private static string CleanDisplayName(string name)
    {
        var n = (name ?? string.Empty).Trim();
        return n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n[..^4] : n;
    }

    public void Dispose()
    {
        FlushNow();
    }
}
