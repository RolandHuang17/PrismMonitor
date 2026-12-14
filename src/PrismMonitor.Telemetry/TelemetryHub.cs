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
    private readonly RingBuffer<double> _fpsHist = new(60);
    private readonly RingBuffer<double> _frameTimeHist = new(60);
    private readonly string _cpuName = HardwareSensorCollector.GetCpuFriendlyName();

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

        // Prime initial lightweight system deltas only (avoid eager full 300-proc + PDH warmup in idle tray mode)
        _nicCollector.SampleDelta();
        _processCollector.SampleSystemCpuPercent();
        if (HighFrequencyDetailMode)
        {
            _perCoreCpuCollector.SamplePerCoreCpuPercent();
            var (initProcs, _) = _processCollector.SampleAll();
            _cachedProcSamples = initProcs;
        }
        else if (_gpuCollector.IsNvmlAvailable)
        {
            var nvml = _gpuCollector.CollectNvmlOnly();
            if (nvml != null) _cachedGpuSummaries = new List<GpuSummary> { nvml };
        }

        _etwNet.Start();
        _fpsCollector.Start();
        _sensorCollector.Start();

        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => RunLoopAsync(_cts.Token));
    }

    public async Task<TelemetrySnapshot> SampleOnceAsync(CancellationToken ct = default)
    {
        double dt = Math.Max(0.25, _tickWatch.Elapsed.TotalSeconds);
        _tickWatch.Restart();

        // 1. Fast 1Hz system CPU% (GetSystemTimes) & RAM; per-core CPU arrays only needed when Dashboard is visible
        double totalCpu = _processCollector.SampleSystemCpuPercent();
        IReadOnlyList<double> perCoreCpu = HighFrequencyDetailMode
            ? _perCoreCpuCollector.SamplePerCoreCpuPercent()
            : Array.Empty<double>();
        var (ramUsed, ramTotal) = _processCollector.GetSystemMemory();

        // 2. Heavy per-process enumeration + PDH wildcard GPU:
        //    - When Dashboard open (HighFrequencyDetailMode): 1Hz full sample
        //    - When hidden & NVML available: 0.03ms NVML-only fast path (0 process snapshots, 0 PDH wildcard queries!)
        //    - When hidden & no NVML (iGPU-only): 4s fallback so taskbar GPU% still updates
        if (HighFrequencyDetailMode)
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
            if (_cachedProcSamples.Count > 0) _cachedProcSamples = new();
            if (_cachedGpuPerPid.Count > 0) _cachedGpuPerPid = new();

            var nvml = _gpuCollector.CollectNvmlOnly();
            if (nvml != null)
            {
                if (_cachedGpuSummaries.Count == 1 && _cachedGpuSummaries[0].IsDedicated)
                {
                    _cachedGpuSummaries[0] = nvml;
                }
                else
                {
                    _cachedGpuSummaries = new List<GpuSummary> { nvml };
                }
            }
        }
        else if (_lastHeavyProcSampleUtc == DateTime.MinValue ||
                 (DateTime.UtcNow - _lastHeavyProcSampleUtc) >= TimeSpan.FromSeconds(4.0))
        {
            var (_, gpuSummaries) = _gpuCollector.CollectFullWithPdh();
            if (_cachedProcSamples.Count > 0) _cachedProcSamples = new();
            if (_cachedGpuPerPid.Count > 0) _cachedGpuPerPid = new();
            _cachedGpuSummaries = gpuSummaries;
            _lastHeavyProcSampleUtc = DateTime.UtcNow;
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

        // 5. Collect Disk R/W throughput + Battery
        var (diskReadBps, diskWriteBps) = _sensorCollector.SampleDiskThroughput();
        var battery = _batteryCollector.Collect(null);
        var gpusSnapshot = _cachedGpuSummaries.ToList();

        // 6. Merge all per-process telemetry cleanly
        var mergedProcesses = MergeProcesses(_cachedProcSamples, _cachedGpuPerPid, fusion.ProcessTraffics);

        // 7. Update 60s history buffers
        double topGpuLoad = gpusSnapshot.FirstOrDefault(g => g.IsDedicated)?.UsagePercent
                            ?? gpusSnapshot.FirstOrDefault()?.UsagePercent
                            ?? 0;

        _directDownHist.Add(netSummary.DirectDownBps);
        _proxyDownHist.Add(netSummary.ProxyDownBps);
        _cpuHist.Add(totalCpu);
        _gpuHist.Add(topGpuLoad);
        _fpsHist.Add(fps.IsActive ? fps.CurrentFps : 0);
        _frameTimeHist.Add(fps.IsActive ? fps.FrameTimeMs : 0);

        var snapshot = new TelemetrySnapshot
        {
            Timestamp = nowLocal,
            Network = netSummary,
            Hardware = new HardwareSummary
            {
                CpuName = _cpuName,
                CpuUsagePercent = Math.Round(totalCpu, 1),
                PerCoreCpuPercent = perCoreCpu,
                RamUsedBytes = ramUsed,
                RamTotalBytes = ramTotal,
                Gpus = gpusSnapshot,
                TotalDiskReadBps = diskReadBps,
                TotalDiskWriteBps = diskWriteBps,
                Battery = battery,
                IsElevated = _sensorCollector.IsElevated
            },
            Fps = fps,
            History = new TelemetryHistory
            {
                DirectDownSeries = _directDownHist.ToArray(),
                ProxyDownSeries = _proxyDownHist.ToArray(),
                CpuSeries = _cpuHist.ToArray(),
                GpuSeries = _gpuHist.ToArray(),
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
