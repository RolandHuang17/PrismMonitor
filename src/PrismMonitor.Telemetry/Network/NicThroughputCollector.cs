using System.Net.NetworkInformation;

namespace PrismMonitor.Telemetry.Network;

public sealed class NicThroughputCollector
{
    private readonly Dictionary<string, (long Sent, long Recv)> _prevById = new(StringComparer.Ordinal);

    public (long UpDelta, long DownDelta, string ActiveAdapterName) SampleDelta()
    {
        long totalUp = 0;
        long totalDown = 0;
        string bestName = string.Empty;
        long bestTraffic = -1;

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

                var desc = nic.Description ?? string.Empty;
                if (desc.Contains("Clash", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("Mihomo", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("Wintun", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("TAP-Windows", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("Virtual", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var stats = nic.GetIPStatistics();
                long sent = stats.BytesSent;
                long recv = stats.BytesReceived;

                if (_prevById.TryGetValue(nic.Id, out var prev))
                {
                    long du = Math.Max(0, sent - prev.Sent);
                    long dd = Math.Max(0, recv - prev.Recv);
                    totalUp += du;
                    totalDown += dd;
                    if (du + dd > bestTraffic)
                    {
                        bestTraffic = du + dd;
                        bestName = nic.Name;
                    }
                }
                else if (string.IsNullOrEmpty(bestName))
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
}
