using System.Runtime.InteropServices;

namespace PrismMonitor.Telemetry.Network;

public static class NativeTcpTable
{
    private const int AfInet = 2;
    private const int AfInet6 = 23;
    private const int TcpTableOwnerPidAll = 5;
    private const int UdpTableOwnerPid = 1;
    private const int ErrorInsufficientBuffer = 122;

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(
        IntPtr pTcpTable,
        ref int pdwSize,
        bool bOrder,
        int ulAf,
        int tableClass,
        uint reserved);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedUdpTable(
        IntPtr pUdpTable,
        ref int pdwSize,
        bool bOrder,
        int ulAf,
        int tableClass,
        uint reserved);

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcpRowOwnerPid
    {
        public uint State;
        public uint LocalAddr;
        public uint LocalPort;
        public uint RemoteAddr;
        public uint RemotePort;
        public int OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcp6RowOwnerPid
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] LocalAddr;
        public uint LocalScopeId;
        public uint LocalPort;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] RemoteAddr;
        public uint RemoteScopeId;
        public uint RemotePort;
        public uint State;
        public int OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibUdpRowOwnerPid
    {
        public uint LocalAddr;
        public uint LocalPort;
        public int OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibUdp6RowOwnerPid
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] LocalAddr;
        public uint LocalScopeId;
        public uint LocalPort;
        public int OwningPid;
    }

    public readonly record struct PortPidMap(
        Dictionary<int, int> TcpPorts,
        Dictionary<int, int> UdpPorts)
    {
        public int? Resolve(string network, int port)
        {
            if (port <= 0) return null;
            if (network.Equals("udp", StringComparison.OrdinalIgnoreCase))
            {
                return UdpPorts.TryGetValue(port, out var pid) ? pid : null;
            }

            if (TcpPorts.TryGetValue(port, out var tcpPid))
                return tcpPid;
            return UdpPorts.TryGetValue(port, out var udpPid) ? udpPid : null;
        }
    }

    public static PortPidMap CaptureSnapshot()
    {
        var tcp = new Dictionary<int, int>();
        var udp = new Dictionary<int, int>();

        ReadTcp4(tcp);
        ReadTcp6(tcp);
        ReadUdp4(udp);
        ReadUdp6(udp);

        return new PortPidMap(tcp, udp);
    }

    private static int NetworkOrderPort(uint rawPort)
    {
        return (int)(((rawPort & 0xFF) << 8) | ((rawPort >> 8) & 0xFF));
    }

    private static void ReadTcp4(Dictionary<int, int> map)
    {
        int size = 0;
        if (GetExtendedTcpTable(IntPtr.Zero, ref size, false, AfInet, TcpTableOwnerPidAll, 0) != ErrorInsufficientBuffer || size <= 0)
            return;

        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buffer, ref size, false, AfInet, TcpTableOwnerPidAll, 0) == 0)
            {
                int count = Marshal.ReadInt32(buffer);
                IntPtr rowPtr = IntPtr.Add(buffer, 4);
                int rowSize = Marshal.SizeOf<MibTcpRowOwnerPid>();
                for (int i = 0; i < count; i++)
                {
                    var row = Marshal.PtrToStructure<MibTcpRowOwnerPid>(rowPtr);
                    int port = NetworkOrderPort(row.LocalPort);
                    if (port > 0 && row.OwningPid > 0)
                        map.TryAdd(port, row.OwningPid);
                    rowPtr = IntPtr.Add(rowPtr, rowSize);
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static void ReadTcp6(Dictionary<int, int> map)
    {
        int size = 0;
        if (GetExtendedTcpTable(IntPtr.Zero, ref size, false, AfInet6, TcpTableOwnerPidAll, 0) != ErrorInsufficientBuffer || size <= 0)
            return;

        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buffer, ref size, false, AfInet6, TcpTableOwnerPidAll, 0) == 0)
            {
                int count = Marshal.ReadInt32(buffer);
                IntPtr rowPtr = IntPtr.Add(buffer, 4);
                int rowSize = Marshal.SizeOf<MibTcp6RowOwnerPid>();
                for (int i = 0; i < count; i++)
                {
                    var row = Marshal.PtrToStructure<MibTcp6RowOwnerPid>(rowPtr);
                    int port = NetworkOrderPort(row.LocalPort);
                    if (port > 0 && row.OwningPid > 0)
                        map.TryAdd(port, row.OwningPid);
                    rowPtr = IntPtr.Add(rowPtr, rowSize);
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static void ReadUdp4(Dictionary<int, int> map)
    {
        int size = 0;
        if (GetExtendedUdpTable(IntPtr.Zero, ref size, false, AfInet, UdpTableOwnerPid, 0) != ErrorInsufficientBuffer || size <= 0)
            return;

        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedUdpTable(buffer, ref size, false, AfInet, UdpTableOwnerPid, 0) == 0)
            {
                int count = Marshal.ReadInt32(buffer);
                IntPtr rowPtr = IntPtr.Add(buffer, 4);
                int rowSize = Marshal.SizeOf<MibUdpRowOwnerPid>();
                for (int i = 0; i < count; i++)
                {
                    var row = Marshal.PtrToStructure<MibUdpRowOwnerPid>(rowPtr);
                    int port = NetworkOrderPort(row.LocalPort);
                    if (port > 0 && row.OwningPid > 0)
                        map.TryAdd(port, row.OwningPid);
                    rowPtr = IntPtr.Add(rowPtr, rowSize);
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static void ReadUdp6(Dictionary<int, int> map)
    {
        int size = 0;
        if (GetExtendedUdpTable(IntPtr.Zero, ref size, false, AfInet6, UdpTableOwnerPid, 0) != ErrorInsufficientBuffer || size <= 0)
            return;

        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedUdpTable(buffer, ref size, false, AfInet6, UdpTableOwnerPid, 0) == 0)
            {
                int count = Marshal.ReadInt32(buffer);
                IntPtr rowPtr = IntPtr.Add(buffer, 4);
                int rowSize = Marshal.SizeOf<MibUdp6RowOwnerPid>();
                for (int i = 0; i < count; i++)
                {
                    var row = Marshal.PtrToStructure<MibUdp6RowOwnerPid>(rowPtr);
                    int port = NetworkOrderPort(row.LocalPort);
                    if (port > 0 && row.OwningPid > 0)
                        map.TryAdd(port, row.OwningPid);
                    rowPtr = IntPtr.Add(rowPtr, rowSize);
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
