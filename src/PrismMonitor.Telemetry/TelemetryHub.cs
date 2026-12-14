using System.Diagnostics;
using PrismMonitor.Core.Models;
using PrismMonitor.Core.Services;
using PrismMonitor.Core.Utils;
using PrismMonitor.Telemetry.Graphics;
using PrismMonitor.Telemetry.Hardware;
using PrismMonitor.Telemetry.Network;
using PrismMonitor.Telemetry.Processes;

namespace PrismMonitor.Telemetry;

public sealed class TelemetryHub : IDisposable
{
    private readonly MihomoPipeClient _mihomo = new();
    private readonly LatencyProbeCollector _latencyProbe;
    private readonly EtwNetworkCollector _etwNet;
    private readonly NicThroughputCollector _nicCollector = new();
    private readonly TrafficFusionEngine _fusionEngine = new();
    private readonly ProcessResourceCollector _processCollector = new();
    private readonly PerCoreCpuCollector _perCoreCpuCollector = new();
    private readonly GpuProcessCollector _gpuCollector = new();
    private readonly EtwFpsCollector _fpsCollector;
    private readonly HardwareSensorCollector _sensorCollector = new();
    private readonly BatteryCollector _batteryCollector = new();
    private readonly MemoryCleanerService _memoryCleaner = new();

    private List<ProcessResourceSample> _cachedProcSamples = new();
    private Dictionary<int, ProcessGpuSample> _cachedGpuPerPid = new();
    private List<GpuSummary> _cachedGpuSummaries = new();
    private DateTime _lastHeavyProcSampleUtc = DateTime.MinValue;

    public TrafficLedgerStore Ledger { get; }
    public volatile bool HighFrequencyDetailMode;

    public TelemetryHub(string etwSessionSuffix = "", string? customLedgerPath = null)
    {
        _latencyProbe = new LatencyProbeCollector(_mihomo);
        _etwNet = new EtwNetworkCollector(etwSessionSuffix);
        _fpsCollector = new EtwFpsCollector(etwSessionSuffix);
        Ledger = new TrafficLedgerStore(customLedgerPath);
    }

    private readonly RingBuffer<double> _directDownHist = new(60);
    private readonly RingBuffer<double> _proxyDownHist = new(60);
    private readonly RingBuffer<double> _cpuHist = new(60);
    private readonly RingBuffer<double> _gpuHist = new(60);
    private readonly RingBuffer<double> _cpuTempHist = new(60);
    private readonly RingBuffer<double> _gpuTempHist = new(60);
    private readonly RingBuffer<double> _fpsHist = new(60);
    private readonly RingBuffer<double> _frameTimeHist = new(60);

    private readonly Stopwatch _tickWatch = Stopwatch.StartNew();
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private int _intervalMs = 1000;

    public event Action<TelemetrySnapshot>? SnapshotUpdated;
    public TelemetrySnapshot LatestSnapshot { get; private set; } = new();

    public void UpdateSettings(AppSettings settings)
    {
        _intervalMs = Math.Clamp(settings.RefreshIntervalMs, 500, 5000);
        _nicCollector.PreferredAdapterName = settings.PreferredNetworkAdapter;
        _latencyProbe.Enabled = settings.EnableLatencyProbe;
        _mihomo.EndpointOverride = settings.MihomoEndpointOverride;
        _mihomo.SecretOverride = settings.MihomoSecretOverride;
    }

    public IReadOnlyList<string> GetAvailableNetworkAdapters() => _nicCollector.GetAvailableAdapters();

    public Task<bool> CloseProxyConnectionAsync(string connectionId, CancellationToken ct = default)
        => _mihomo.CloseConnectionAsync(connectionId, ct);

    public Task<int> CloseProxyConnectionsAsync(IEnumerable<string> connectionIds, CancellationToken ct = default)
        => _mihomo.CloseConnectionsByIdsAsync(connectionIds, ct);

    public Task<(int? DirectMs, int? ProxyMs, string ProxyNode)> TriggerLatencyProbeAsync(CancellationToken ct = default)
    {
        var topNode = ResolveTopActiveProxyNode(LatestSnapshot.ActiveProxyConnections);
        return _latencyProbe.ProbeNowAsync(topNode, LatestSnapshot.Network.MihomoConnected, ct);
    }

    public Task<MemoryCleanResult> CleanBackgroundMemoryAsync()
        => _memoryCleaner.CleanBackgroundMemoryAsync(() => _processCollector.GetSystemMemory());

    public void Start()
    {
        if (_loopTask != null) return;

        // Prime initial deltas
        _nicCollector.SampleDelta();
        _processCollector.SampleSystemCpuPercent();
        _perCoreCpuCollector.SamplePerCoreCpuPercent();
        var (initProcs, _) = _processCollector.SampleAll();
        _cachedProcSamples = initProcs;

        _etwNet.Start();
        _fpsCollector.Start();
        _sensorCollector.Start(includeGpuInLhm: !_gpuCollector.IsNvmlAvailable);

        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => RunLoopAsync(_cts.Token));
    }

    public async Task<TelemetrySnapshot> SampleOnceAsync(CancellationToken ct = default)
    {
        double dt = Math.Max(0.25, _tickWatch.Elapsed.TotalSeconds);
        _tickWatch.Restart();

        // 1. Fast 1Hz system CPU% (GetSystemTimes) & RAM & Per-Core CPU (0.02ms NtQuerySystemInformation)
        double totalCpu = _processCollector.SampleSystemCpuPercent();
        var perCoreCpu = _perCoreCpuCollector.SamplePerCoreCpuPercent();
        var (ramUsed, ramTotal) = _processCollector.GetSystemMemory();

        // 2. Heavy per-process enumeration + PDH wildcard GPU: 1s when dashboard open, 4s when minimized/background
        bool runHeavySample = HighFrequencyDetailMode ||
                              _lastHeavyProcSampleUtc == DateTime.MinValue ||
                              (DateTime.UtcNow - _lastHeavyProcSampleUtc) >= TimeSpan.FromSeconds(4.0);

        if (runHeavySample)
        {
            var (procSamples, _) = _processCollector.SampleAll();
            _cachedProcSamples = procSamples;
            var (gpuPerPid, gpuSummaries) = _gpuCollector.CollectFullWithPdh();
            _cachedGpuPerPid = gpuPerPid;
            _cachedGpuSummaries = gpuSummaries;
            _lastHeavyProcSampleUtc = DateTime.UtcNow;
        }
        else if (_gpuCollector.IsNvmlAvailable)
        {
            // Keep top-level NVML GPU temp/load/VRAM fresh at 1Hz with ~0.03ms and zero PDH wildcard overhead
            var nvml = _gpuCollector.CollectNvmlOnly();
            if (nvml != null)
            {
                var updated = new List<GpuSummary>(_cachedGpuSummaries.Count + 1) { nvml };
                foreach (var g in _cachedGpuSummaries)
                {
                    if (!g.IsDedicated) updated.Add(g);
                }
                _cachedGpuSummaries = updated;
            }
        }

        // 3. Collect Mihomo + ETW Network + NIC ground truth
        var mihomoTask = _mihomo.PollAsync(dt, _processCollector.ResolvePid, ct);
        var etwDeltas = _etwNet.DrainDeltas();
        var (nicUp, nicDown, activeNic) = _nicCollector.SampleDelta();
        var mihomoResult = await mihomoTask.ConfigureAwait(false);
        _etwNet.TunModeActive = mihomoResult.IsTunEnabled;

        var fusion = _fusionEngine.Fuse(new TrafficFusionInput
        {
            ElapsedSeconds = dt,
            EtwAvailable = _etwNet.IsAvailable,
            EtwPidDeltas = etwDeltas,
            Mihomo = mihomoResult,
            NicTotalUpDeltaBytes = nicUp,
            NicTotalDownDeltaBytes = nicDown,
            ActiveAdapterName = activeNic,
            PidResolver = _processCollector.ResolvePid
        });

        // Record persistent daily traffic ledger
        var nowLocal = DateTime.Now;
        Ledger.RecordDeltas(
            nowLocal,
            fusion.DeltaDirectUpBytes,
            fusion.DeltaDirectDownBytes,
            fusion.DeltaProxyUpBytes,
            fusion.DeltaProxyDownBytes,
            fusion.ProcessTraffics.Values.Select(p => (
                p.Name,
                p.ExecutablePath,
                p.DeltaDirectUpBytes,
                p.DeltaDirectDownBytes,
                p.DeltaProxyUpBytes,
                p.DeltaProxyDownBytes,
                p.TopProxyNode)));

        var todayLedger = Ledger.GetSummary(nowLocal, 1);
        var activeTopNode = ResolveTopActiveProxyNode(mihomoResult.Connections);
        _latencyProbe.ScheduleIfDue(HighFrequencyDetailMode, activeTopNode, fusion.Summary.MihomoConnected);

        var netSummary = new NetworkSummary
        {
            TotalUpBps = fusion.Summary.TotalUpBps,
            TotalDownBps = fusion.Summary.TotalDownBps,
            DirectUpBps = fusion.Summary.DirectUpBps,
            DirectDownBps = fusion.Summary.DirectDownBps,
            ProxyUpBps = fusion.Summary.ProxyUpBps,
            ProxyDownBps = fusion.Summary.ProxyDownBps,
            SessionDirectUpBytes = fusion.Summary.SessionDirectUpBytes,
            SessionDirectDownBytes = fusion.Summary.SessionDirectDownBytes,
            SessionProxyUpBytes = fusion.Summary.SessionProxyUpBytes,
            SessionProxyDownBytes = fusion.Summary.SessionProxyDownBytes,
            TodayDirectBytes = todayLedger.TotalDirectBytes,
            TodayProxyBytes = todayLedger.TotalProxyBytes,
            MihomoConnected = fusion.Summary.MihomoConnected,
            MihomoVersion = fusion.Summary.MihomoVersion,
            IsTunModeActive = fusion.Summary.IsTunModeActive,
            EtwNetworkAvailable = fusion.Summary.EtwNetworkAvailable,
            ActiveAdapterName = fusion.Summary.ActiveAdapterName,
            DirectPingMs = _latencyProbe.DirectPingMs,
            ProxyPingMs = _latencyProbe.ProxyPingMs,
            ProxyPingNode = _latencyProbe.ProxyPingNode
        };

        // 4. Collect FPS
        var fps = _fpsCollector.Sample(_processCollector.ResolvePid);

        // 5. Collect Hardware Temperatures + Disk R/W throughput + Battery
        var sensors = _sensorCollector.Collect();
        var (diskReadBps, diskWriteBps) = _sensorCollector.SampleDiskThroughput();
        var battery = _batteryCollector.Collect(sensors.BatterySensors);
        var enrichedGpus = EnrichGpuSummaries(_cachedGpuSummaries, sensors);

        // 6. Merge all per-process telemetry cleanly
        var mergedProcesses = MergeProcesses(_cachedProcSamples, _cachedGpuPerPid, fusion.ProcessTraffics);

        // 7. Update 60s history buffers
        double topGpuLoad = enrichedGpus.FirstOrDefault(g => g.IsDedicated)?.UsagePercent
                            ?? enrichedGpus.FirstOrDefault()?.UsagePercent
                            ?? 0;
        double topGpuTemp = enrichedGpus.FirstOrDefault(g => g.TempC.HasValue)?.TempC ?? 0;

        _directDownHist.Add(netSummary.DirectDownBps);
        _proxyDownHist.Add(netSummary.ProxyDownBps);
        _cpuHist.Add(totalCpu);
        _gpuHist.Add(topGpuLoad);
        _cpuTempHist.Add(sensors.CpuTempC ?? 0);
        _gpuTempHist.Add(topGpuTemp);
        _fpsHist.Add(fps.IsActive ? fps.CurrentFps : 0);
        _frameTimeHist.Add(fps.IsActive ? fps.FrameTimeMs : 0);

        var snapshot = new TelemetrySnapshot
        {
            Timestamp = nowLocal,
            Network = netSummary,
            Hardware = new HardwareSummary
            {
                CpuName = sensors.CpuName,
                CpuUsagePercent = Math.Round(totalCpu, 1),
                CpuTempC = sensors.CpuTempC,
                CpuPackagePowerW = sensors.CpuPackagePowerW,
                PerCoreCpuPercent = perCoreCpu,
                RamUsedBytes = ramUsed,
                RamTotalBytes = ramTotal,
                Gpus = enrichedGpus,
                Disks = sensors.Disks,
                TotalDiskReadBps = diskReadBps,
                TotalDiskWriteBps = diskWriteBps,
                Battery = battery,
                AllSensors = sensors.AllSensors,
                IsElevated = sensors.IsElevated,
                IsPawnIoInstalled = sensors.IsPawnIoInstalled,
                SensorStatusMessage = sensors.StatusMessage
            },
            Fps = fps,
            History = new TelemetryHistory
            {
                DirectDownSeries = _directDownHist.ToArray(),
                ProxyDownSeries = _proxyDownHist.ToArray(),
                CpuSeries = _cpuHist.ToArray(),
                GpuSeries = _gpuHist.ToArray(),
                CpuTempSeries = _cpuTempHist.ToArray(),
                GpuTempSeries = _gpuTempHist.ToArray(),
                FpsSeries = _fpsHist.ToArray(),
                FrameTimeSeries = _frameTimeHist.ToArray()
            },
            Processes = mergedProcesses,
            ActiveProxyConnections = mihomoResult.Connections
        };

        LatestSnapshot = snapshot;
        SnapshotUpdated?.Invoke(snapshot);
        return snapshot;
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                await SampleOnceAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // Isolate unexpected loop faults
            }

            int delay = Math.Max(150, _intervalMs - (int)sw.ElapsedMilliseconds);
            try
            {
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private static List<GpuSummary> EnrichGpuSummaries(List<GpuSummary> gpuList, HardwareSensorSnapshot sensors)
    {
        if (gpuList.Count == 0 && sensors.GpuSensors.Count > 0)
        {
            return sensors.GpuSensors.Select(kv => new GpuSummary
            {
                Name = kv.Key,
                IsDedicated = kv.Key.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || kv.Key.Contains("RTX", StringComparison.OrdinalIgnoreCase),
                UsagePercent = kv.Value.Load ?? 0,
                TempC = kv.Value.Temp,
                PowerW = kv.Value.Power
            }).ToList();
        }

        var result = new List<GpuSummary>(gpuList.Count);
        foreach (var g in gpuList)
        {
            if (g.IsDedicated)
            {
                result.Add(g);
            }
            else
            {
                // Enrich integrated GPU temperature from LibreHardwareMonitor if available
                var igpuMatch = sensors.GpuSensors.FirstOrDefault(kv =>
                    kv.Key.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ||
                    kv.Key.Contains("AMD", StringComparison.OrdinalIgnoreCase) ||
                    kv.Key.Contains("Intel", StringComparison.OrdinalIgnoreCase));

                result.Add(new GpuSummary
                {
                    Name = !string.IsNullOrEmpty(igpuMatch.Key) ? igpuMatch.Key : g.Name,
                    IsDedicated = false,
                    Luid = g.Luid,
                    UsagePercent = g.UsagePercent > 0 ? g.UsagePercent : (igpuMatch.Value.Load ?? 0),
                    TempC = g.TempC ?? igpuMatch.Value.Temp,
                    VramUsedBytes = g.VramUsedBytes,
                    VramTotalBytes = g.VramTotalBytes,
                    PowerW = g.PowerW ?? igpuMatch.Value.Power,
                    ClockMhz = g.ClockMhz
                });
            }
        }
        return result;
    }

    private static List<ProcessTelemetry> MergeProcesses(
        List<ProcessResourceSample> procSamples,
        Dictionary<int, ProcessGpuSample> gpuPerPid,
        IReadOnlyDictionary<string, ProcessTrafficBreakdown> trafficMap)
    {
        var result = new List<ProcessTelemetry>(procSamples.Count + 8);
        var matchedTrafficKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Group same-name/same-path or keep per-PID? Keep per-PID for CPU/RAM/GPU accuracy,
        // and map TrafficBreakdown once onto the primary PID (highest RAM) so traffic isn't duplicated across browser tabs!
        var primaryPidByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var bestWsByKey = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        foreach (var p in procSamples)
        {
            var key = TrafficFusionEngine.NormalizeKey(p.ExecutablePath, p.Name);
            if (!bestWsByKey.TryGetValue(key, out long bestWs) || p.WorkingSetBytes > bestWs)
            {
                bestWsByKey[key] = p.WorkingSetBytes;
                primaryPidByKey[key] = p.Pid;
            }
        }

        foreach (var p in procSamples)
        {
            var key = TrafficFusionEngine.NormalizeKey(p.ExecutablePath, p.Name);
            gpuPerPid.TryGetValue(p.Pid, out var gpu);

            ProcessTrafficBreakdown? net = null;
            if (primaryPidByKey.TryGetValue(key, out int primaryPid) && primaryPid == p.Pid)
            {
                if (trafficMap.TryGetValue(key, out net))
                    matchedTrafficKeys.Add(key);
            }

            result.Add(new ProcessTelemetry
            {
                Pid = p.Pid,
                Name = p.Name,
                ExecutablePath = p.ExecutablePath,
                CpuPercent = Math.Round(p.CpuPercent, 1),
                WorkingSetBytes = p.WorkingSetBytes,
                PrivateBytes = p.PrivateBytes,
                GpuPercent = Math.Round(gpu.GpuPercent, 1),
                GpuDedicatedBytes = gpu.DedicatedBytes,
                GpuSharedBytes = gpu.SharedBytes,
                GpuEngineSummary = gpu.EngineSummary,
                DiskReadBps = p.DiskReadBps,
                DiskWriteBps = p.DiskWriteBps,
                DirectUpBps = net?.DirectUpBps ?? 0,
                DirectDownBps = net?.DirectDownBps ?? 0,
                ProxyUpBps = net?.ProxyUpBps ?? 0,
                ProxyDownBps = net?.ProxyDownBps ?? 0,
                SessionDirectBytes = net?.SessionDirectBytes ?? 0,
                SessionProxyBytes = net?.SessionProxyBytes ?? 0,
                TopProxyNode = net?.TopProxyNode ?? string.Empty,
                ActiveProxyConnCount = net?.ActiveProxyConnCount ?? 0,
                IsProxyCore = net?.IsProxyCore ?? TrafficFusionEngine.IsProxyCoreProcess(p.Name)
            });
        }

        // Include any Mihomo traffic entries whose PID exited or wasn't matched to a running process
        foreach (var kv in trafficMap)
        {
            if (matchedTrafficKeys.Contains(kv.Key)) continue;
            var t = kv.Value;
            result.Add(new ProcessTelemetry
            {
                Pid = t.Pid ?? 0,
                Name = t.Name,
                ExecutablePath = t.ExecutablePath,
                DirectUpBps = t.DirectUpBps,
                DirectDownBps = t.DirectDownBps,
                ProxyUpBps = t.ProxyUpBps,
                ProxyDownBps = t.ProxyDownBps,
                SessionDirectBytes = t.SessionDirectBytes,
                SessionProxyBytes = t.SessionProxyBytes,
                TopProxyNode = t.TopProxyNode,
                ActiveProxyConnCount = t.ActiveProxyConnCount,
                IsProxyCore = t.IsProxyCore
            });
        }

        return result;
    }

    private static string? ResolveTopActiveProxyNode(IReadOnlyList<ProxyConnectionRecord> connections)
    {
        return connections
            .Where(c => c.RouteKind == TrafficRouteKind.Proxy && !string.IsNullOrWhiteSpace(c.EffectiveNode))
            .OrderByDescending(c => c.DownBps + c.UpBps)
            .ThenByDescending(c => c.TotalDownloadBytes + c.TotalUploadBytes)
            .Select(c => c.EffectiveNode)
            .FirstOrDefault();
    }

    public void Dispose()
    {
        _cts?.Cancel();
        try { _loopTask?.Wait(1000); } catch { }
        _cts?.Dispose();
        Ledger.Dispose();
        _mihomo.Dispose();
        _etwNet.Dispose();
        _gpuCollector.Dispose();
        _fpsCollector.Dispose();
        _sensorCollector.Dispose();
    }
}
