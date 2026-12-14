using System.IO.Pipes;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using PrismMonitor.Core.Models;

namespace PrismMonitor.Telemetry.Network;

public sealed class MihomoPollResult
{
    public bool Connected { get; init; }
    public string Version { get; init; } = string.Empty;
    public bool IsTunEnabled { get; init; }
    public IReadOnlyList<ProxyConnectionRecord> Connections { get; init; } = Array.Empty<ProxyConnectionRecord>();
    public long DeltaDirectUpBytes { get; init; }
    public long DeltaDirectDownBytes { get; init; }
    public long DeltaProxyUpBytes { get; init; }
    public long DeltaProxyDownBytes { get; init; }
    public IReadOnlyDictionary<string, (long DirectUp, long DirectDown, long ProxyUp, long ProxyDown, string TopNode, int ConnCount, int? Pid, string ProcessPath)> ProcessDeltas { get; init; }
        = new Dictionary<string, (long, long, long, long, string, int, int?, string)>();
}

public sealed class MihomoPipeClient : IDisposable
{
    private readonly Dictionary<string, (long Upload, long Download)> _prevConnTotals = new(StringComparer.Ordinal);
    private HttpClient? _httpClient;
    private string? _activeEndpointKey;
    private string _cachedVersion = string.Empty;
    private bool _cachedTunEnabled;
    private bool _hasSeededBaseline;
    private DateTime _lastMetaCheckUtc = DateTime.MinValue;

    public string EndpointOverride { get; set; } = string.Empty;
    public string SecretOverride { get; set; } = string.Empty;

    public async Task<MihomoPollResult> PollAsync(
        double elapsedSeconds,
        Func<int, (string Name, string Path)> pidResolver,
        CancellationToken ct = default)
    {
        if (elapsedSeconds <= 0.05) elapsedSeconds = 1.0;

        try
        {
            EnsureClient();
            if (_httpClient == null)
            {
                return new MihomoPollResult { Connected = false };
            }

            if (DateTime.UtcNow - _lastMetaCheckUtc > TimeSpan.FromSeconds(10) || string.IsNullOrEmpty(_cachedVersion))
            {
                await RefreshMetadataAsync(_httpClient, ct).ConfigureAwait(false);
                _lastMetaCheckUtc = DateTime.UtcNow;
            }

            using var resp = await _httpClient.GetAsync("http://localhost/connections", ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                ResetClient();
                return new MihomoPollResult { Connected = false };
            }

            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return ParseConnectionsJson(json, elapsedSeconds, null, pidResolver, _cachedVersion, _cachedTunEnabled, lazyPortLookup: true);
        }
        catch
        {
            ResetClient();
            return new MihomoPollResult { Connected = false };
        }
    }

    public MihomoPollResult ParseConnectionsJson(
        string json,
        double elapsedSeconds,
        NativeTcpTable.PortPidMap? portMap,
        Func<int, (string Name, string Path)>? pidResolver,
        string version = "",
        bool isTunEnabled = false,
        bool lazyPortLookup = false,
        DateTimeOffset? utcNowOverride = null)
    {
        if (elapsedSeconds <= 0.05) elapsedSeconds = 1.0;
        var utcNow = utcNowOverride ?? DateTimeOffset.UtcNow;

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var records = new List<ProxyConnectionRecord>();
        var currentIds = new HashSet<string>(StringComparer.Ordinal);
        var procAgg = new Dictionary<string, (long DirectUp, long DirectDown, long ProxyUp, long ProxyDown, string TopNode, int ConnCount, int? Pid, string ProcessPath)>(StringComparer.OrdinalIgnoreCase);

        long totalDirectUp = 0, totalDirectDown = 0, totalProxyUp = 0, totalProxyDown = 0;

        if (root.TryGetProperty("connections", out var connArray) && connArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in connArray.EnumerateArray())
            {
                var id = GetString(item, "id");
                if (string.IsNullOrEmpty(id)) continue;
                currentIds.Add(id);

                long upload = GetInt64(item, "upload");
                long download = GetInt64(item, "download");

                long dUp = 0, dDown = 0;
                if (_prevConnTotals.TryGetValue(id, out var prev))
                {
                    dUp = Math.Max(0, upload - prev.Upload);
                    dDown = Math.Max(0, download - prev.Download);
                }
                else if (_hasSeededBaseline)
                {
                    // Newly observed after baseline: only attribute initial bytes if connection actually started recently
                    var startStr = GetString(item, "start");
                    bool isRecent = !string.IsNullOrEmpty(startStr) &&
                                    DateTimeOffset.TryParse(startStr, out var startedAt) &&
                                    (utcNow - startedAt).TotalSeconds <= Math.Max(3.5, elapsedSeconds * 3.0);
                    if (isRecent)
                    {
                        dUp = upload;
                        dDown = download;
                    }
                }
                _prevConnTotals[id] = (upload, download);

                var chains = GetStringArray(item, "chains");
                var (routeKind, effectiveNode) = ClassifyRoute(chains);

                string rule = GetString(item, "rule");
                string rulePayload = GetString(item, "rulePayload");

                string procName = string.Empty;
                string procPath = string.Empty;
                string host = string.Empty;
                string dstIp = string.Empty;
                string dstPort = string.Empty;
                string network = "tcp";
                int srcPort = 0;

                if (item.TryGetProperty("metadata", out var meta) && meta.ValueKind == JsonValueKind.Object)
                {
                    procName = GetString(meta, "process");
                    procPath = GetString(meta, "processPath");
                    host = GetString(meta, "host");
                    dstIp = GetString(meta, "destinationIP");
                    dstPort = GetString(meta, "destinationPort");
                    var netVal = GetString(meta, "network");
                    if (!string.IsNullOrEmpty(netVal)) network = netVal;
                    if (int.TryParse(GetString(meta, "sourcePort"), out var sp))
                        srcPort = sp;
                }

                int? resolvedPid = null;
                if (srcPort > 0 && (string.IsNullOrEmpty(procName) || string.IsNullOrEmpty(procPath)))
                {
                    if (!portMap.HasValue && lazyPortLookup)
                        portMap = NativeTcpTable.CaptureSnapshot();

                    if (portMap.HasValue)
                    {
                        resolvedPid = portMap.Value.Resolve(network, srcPort);
                        if (resolvedPid.HasValue && pidResolver != null)
                        {
                            var (resolvedName, resolvedPath) = pidResolver(resolvedPid.Value);
                            if (string.IsNullOrEmpty(procName) && !string.IsNullOrEmpty(resolvedName))
                                procName = resolvedName;
                            if (string.IsNullOrEmpty(procPath) && !string.IsNullOrEmpty(resolvedPath))
                                procPath = resolvedPath;
                        }
                    }
                }

                if (string.IsNullOrEmpty(procName) && !string.IsNullOrEmpty(procPath))
                    procName = Path.GetFileName(procPath);
                if (string.IsNullOrEmpty(procName))
                    procName = "Unknown";

                var procKey = !string.IsNullOrEmpty(procPath) ? procPath : procName;

                if (routeKind == TrafficRouteKind.Direct)
                {
                    totalDirectUp += dUp;
                    totalDirectDown += dDown;
                }
                else if (routeKind == TrafficRouteKind.Proxy)
                {
                    totalProxyUp += dUp;
                    totalProxyDown += dDown;
                }

                if (!procAgg.TryGetValue(procKey, out var agg))
                    agg = (0, 0, 0, 0, string.Empty, 0, resolvedPid, procPath);

                if (routeKind == TrafficRouteKind.Direct)
                {
                    agg.DirectUp += dUp;
                    agg.DirectDown += dDown;
                }
                else if (routeKind == TrafficRouteKind.Proxy)
                {
                    agg.ProxyUp += dUp;
                    agg.ProxyDown += dDown;
                    if (string.IsNullOrEmpty(agg.TopNode) && !string.IsNullOrEmpty(effectiveNode))
                        agg.TopNode = effectiveNode;
                }

                agg.ConnCount += 1;
                if (!agg.Pid.HasValue && resolvedPid.HasValue) agg.Pid = resolvedPid;
                if (string.IsNullOrEmpty(agg.ProcessPath) && !string.IsNullOrEmpty(procPath)) agg.ProcessPath = procPath;
                procAgg[procKey] = agg;

                records.Add(new ProxyConnectionRecord
                {
                    Id = id,
                    ProcessName = procName,
                    ProcessPath = procPath,
                    Pid = resolvedPid,
                    Host = host,
                    DestinationIp = dstIp,
                    DestinationPort = dstPort,
                    Network = network,
                    Rule = rule,
                    RulePayload = rulePayload,
                    Chains = chains,
                    RouteKind = routeKind,
                    EffectiveNode = effectiveNode,
                    UpBps = dUp / elapsedSeconds,
                    DownBps = dDown / elapsedSeconds,
                    TotalUploadBytes = upload,
                    TotalDownloadBytes = download
                });
            }
        }

        // Prune closed connections
        foreach (var staleId in _prevConnTotals.Keys.Where(k => !currentIds.Contains(k)).ToList())
        {
            _prevConnTotals.Remove(staleId);
        }

        _hasSeededBaseline = true;

        return new MihomoPollResult
        {
            Connected = true,
            Version = version,
            IsTunEnabled = isTunEnabled,
            Connections = records,
            DeltaDirectUpBytes = totalDirectUp,
            DeltaDirectDownBytes = totalDirectDown,
            DeltaProxyUpBytes = totalProxyUp,
            DeltaProxyDownBytes = totalProxyDown,
            ProcessDeltas = procAgg
        };
    }

    public async Task<bool> CloseConnectionAsync(string connectionId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(connectionId)) return false;
        try
        {
            EnsureClient();
            if (_httpClient == null) return false;
            using var resp = await _httpClient.DeleteAsync($"http://localhost/connections/{Uri.EscapeDataString(connectionId)}", ct).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task<int> CloseConnectionsByIdsAsync(IEnumerable<string> ids, CancellationToken ct = default)
    {
        int closed = 0;
        foreach (var id in ids.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal))
        {
            if (await CloseConnectionAsync(id, ct).ConfigureAwait(false))
                closed++;
        }
        return closed;
    }

    public async Task<int?> MeasureProxyDelayAsync(string proxyName, int timeoutMs = 2500, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(proxyName) ||
            proxyName.Equals("DIRECT", StringComparison.OrdinalIgnoreCase) ||
            proxyName.Equals("REJECT", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            EnsureClient();
            if (_httpClient == null) return null;
            var url = $"http://localhost/proxies/{Uri.EscapeDataString(proxyName)}/delay?timeout={Math.Clamp(timeoutMs, 500, 8000)}&url=http://www.gstatic.com/generate_204";
            using var resp = await _httpClient.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return ParseDelayResponse(json);
        }
        catch
        {
            return null;
        }
    }

    public static int? ParseDelayResponse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("delay", out var val) && val.TryGetInt32(out int ms) && ms > 0)
                return ms;
        }
        catch
        {
            // Ignore malformed JSON
        }
        return null;
    }

    public static (TrafficRouteKind RouteKind, string EffectiveNode) ClassifyRoute(string[] chains)
    {
        if (chains == null || chains.Length == 0)
            return (TrafficRouteKind.Direct, "DIRECT");

        foreach (var c in chains)
        {
            if (c.Equals("REJECT", StringComparison.OrdinalIgnoreCase) ||
                c.Equals("REJECT-DROP", StringComparison.OrdinalIgnoreCase))
            {
                return (TrafficRouteKind.Reject, "REJECT");
            }
        }

        foreach (var c in chains)
        {
            if (c.Equals("DIRECT", StringComparison.OrdinalIgnoreCase))
            {
                return (TrafficRouteKind.Direct, "DIRECT");
            }
        }

        // In Mihomo /connections, chains[0] is typically the leaf outbound node, e.g. ["🇭🇰 香港 01", "Proxy"]
        var leaf = chains.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c) && !c.Equals("GLOBAL", StringComparison.OrdinalIgnoreCase))
                   ?? chains[0];
        return (TrafficRouteKind.Proxy, leaf);
    }

    private async Task RefreshMetadataAsync(HttpClient client, CancellationToken ct)
    {
        try
        {
            using var verResp = await client.GetAsync("http://localhost/version", ct).ConfigureAwait(false);
            if (verResp.IsSuccessStatusCode)
            {
                using var verDoc = JsonDocument.Parse(await verResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                if (verDoc.RootElement.TryGetProperty("version", out var v))
                    _cachedVersion = v.GetString() ?? string.Empty;
            }

            using var cfgResp = await client.GetAsync("http://localhost/configs", ct).ConfigureAwait(false);
            if (cfgResp.IsSuccessStatusCode)
            {
                using var cfgDoc = JsonDocument.Parse(await cfgResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                if (cfgDoc.RootElement.TryGetProperty("tun", out var tun) &&
                    tun.ValueKind == JsonValueKind.Object &&
                    tun.TryGetProperty("enable", out var enable))
                {
                    _cachedTunEnabled = enable.ValueKind == JsonValueKind.True;
                }
            }
        }
        catch
        {
            // Metadata refresh is best-effort
        }
    }

    private void EnsureClient()
    {
        if (!string.IsNullOrWhiteSpace(EndpointOverride))
        {
            var key = $"http:{EndpointOverride}|{SecretOverride}";
            if (_httpClient != null && _activeEndpointKey == key) return;

            ResetClient();
            var baseUri = EndpointOverride.TrimEnd('/');
            var client = new HttpClient { BaseAddress = new Uri(baseUri), Timeout = TimeSpan.FromSeconds(2) };
            if (!string.IsNullOrWhiteSpace(SecretOverride))
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", SecretOverride);
            _httpClient = client;
            _activeEndpointKey = key;
            return;
        }

        var pipeName = DiscoverMihomoPipe();
        if (string.IsNullOrEmpty(pipeName))
        {
            ResetClient();
            return;
        }

        var pipeKey = $"pipe:{pipeName}";
        if (_httpClient != null && _activeEndpointKey == pipeKey) return;

        ResetClient();
        var handler = new SocketsHttpHandler
        {
            ConnectCallback = async (_, token) =>
            {
                var stream = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                try
                {
                    await stream.ConnectAsync(1500, token).ConfigureAwait(false);
                    return stream;
                }
                catch
                {
                    stream.Dispose();
                    throw;
                }
            }
        };

        var pipeClient = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2) };
        if (!string.IsNullOrWhiteSpace(SecretOverride))
            pipeClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", SecretOverride);

        _httpClient = pipeClient;
        _activeEndpointKey = pipeKey;
    }

    private static string? DiscoverMihomoPipe()
    {
        try
        {
            var pipes = Directory.GetFiles(@"\\.\pipe\");
            foreach (var full in pipes)
            {
                var name = Path.GetFileName(full);
                if (name.StartsWith("verge-mihomo", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("mihomo", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("clash-mihomo", StringComparison.OrdinalIgnoreCase))
                {
                    return name;
                }
            }
        }
        catch
        {
            // Ignore pipe enumeration issues
        }
        return null;
    }

    private void ResetClient()
    {
        _httpClient?.Dispose();
        _httpClient = null;
        _activeEndpointKey = null;
        _hasSeededBaseline = false;
        _prevConnTotals.Clear();
    }

    private static string GetString(JsonElement el, string prop)
    {
        return el.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.String
            ? val.GetString() ?? string.Empty
            : string.Empty;
    }

    private static long GetInt64(JsonElement el, string prop)
    {
        return el.TryGetProperty(prop, out var val) && val.TryGetInt64(out var num) ? num : 0;
    }

    private static string[] GetStringArray(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var val) || val.ValueKind != JsonValueKind.Array)
            return Array.Empty<string>();

        var list = new List<string>();
        foreach (var item in val.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
                list.Add(item.GetString() ?? string.Empty);
        }
        return list.ToArray();
    }

    public void Dispose()
    {
        ResetClient();
    }
}
