using System.Net.NetworkInformation;

namespace PrismMonitor.Telemetry.Network;

public sealed class NicThroughputCollector
{
    private readonly Dictionary<string, (long Sent, long Recv)> _prevById = new(StringComparer.Ordinal);

    public string PreferredAdapterName { get; set; } = string.Empty;

    public IReadOnlyList<string> GetAvailableAdapters()
    {
        var list = new List<string>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (!IsPhysicalActiveNic(nic)) continue;
                list.Add(nic.Name);
            }
        }
        catch
        {
            // Ignore transient NIC enumeration errors
        }
        return list;
    }

    public (long UpDelta, long DownDelta, string ActiveAdapterName) SampleDelta()
    {
        long totalUp = 0;
        long totalDown = 0;
        string bestName = string.Empty;
        long bestTraffic = -1;
        string preferred = PreferredAdapterName?.Trim() ?? string.Empty;

        try
        {
            var nics = NetworkInterface.GetAllNetworkInterfaces();
            bool hasPreferredMatch = !string.IsNullOrEmpty(preferred) &&
                nics.Any(n => IsPhysicalActiveNic(n) && n.Name.Equals(preferred, StringComparison.OrdinalIgnoreCase));

            foreach (var nic in nics)
            {
                if (!IsPhysicalActiveNic(nic)) continue;

                var stats = nic.GetIPStatistics();
                long sent = stats.BytesSent;
                long recv = stats.BytesReceived;

                bool include = !hasPreferredMatch || nic.Name.Equals(preferred, StringComparison.OrdinalIgnoreCase);

                if (_prevById.TryGetValue(nic.Id, out var prev))
                {
                    long du = Math.Max(0, sent - prev.Sent);
                    long dd = Math.Max(0, recv - prev.Recv);
                    if (include)
                    {
                        totalUp += du;
                        totalDown += dd;
                        if (du + dd > bestTraffic)
                        {
                            bestTraffic = du + dd;
                            bestName = nic.Name;
                        }
                    }
                }
                else if (include && string.IsNullOrEmpty(bestName))
                {
                    bestName = nic.Name;
                }

                _prevById[nic.Id] = (sent, recv);
            }
        }
        catch
        {
            // Ignore transient NIC enumeration errors
        }

        return (totalUp, totalDown, bestName);
    }

    private static bool IsPhysicalActiveNic(NetworkInterface nic)
    {
        if (nic.OperationalStatus != OperationalStatus.Up) return false;
        if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) return false;

        var desc = nic.Description ?? string.Empty;
        if (desc.Contains("Clash", StringComparison.OrdinalIgnoreCase) ||
            desc.Contains("Mihomo", StringComparison.OrdinalIgnoreCase) ||
            desc.Contains("Wintun", StringComparison.OrdinalIgnoreCase) ||
            desc.Contains("TAP-Windows", StringComparison.OrdinalIgnoreCase) ||
            desc.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase) ||
            desc.Contains("Virtual", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return true;
    }
}
