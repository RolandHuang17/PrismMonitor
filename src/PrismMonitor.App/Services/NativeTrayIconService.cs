using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PrismMonitor.App.Services;

public sealed class NativeTrayIconService : IDisposable
{
    private const int WmTrayCallback = 0x8001;
    private const int WmLButtonUp = 0x0202;
    private const int WmRButtonUp = 0x0205;
    private const int WmContextMenu = 0x007B;
    private const int NinSelect = 0x0400;
    private const int NinKeySelect = 0x0401;

    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;
    private const uint NimSetVersion = 0x00000004;
    private const uint NotifyIconVersion4 = 4;

    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint NifInfo = 0x00000010;

    private const uint NiifInfo = 0x00000001;
    private const uint NiifWarning = 0x00000002;
    private const int SmCxSmIcon = 49;

    private readonly HwndSource _sink;
    private readonly uint _taskbarCreatedMsg;
    private readonly IntPtr _hIcon;
    private readonly uint _iconId = 1;
    private string _tooltip;
    private bool _added;
    private bool _disposed;

    public event Action? LeftClick;
    public event Action<int, int>? RightClick;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NotifyIconData lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint lpPoint);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreateIconFromResourceEx(
        byte[] presbits,
        uint dwResSize,
        bool fIcon,
        uint dwVer,
        int cxDesired,
        int cyDesired,
        uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public NativeTrayIconService(string initialTooltip)
    {
        _tooltip = Truncate(initialTooltip, 127);
        _taskbarCreatedMsg = RegisterWindowMessage("TaskbarCreated");
        _hIcon = LoadResourceTrayIcon();

        var p = new HwndSourceParameters("PrismMonitorTraySink")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _sink = new HwndSource(p);
        _sink.AddHook(WndProc);

        AddIcon();
    }

    private void AddIcon()
    {
        if (_disposed || _sink.Handle == IntPtr.Zero) return;

        var nid = CreateBaseData(NifMessage | NifIcon | NifTip);
        nid.uCallbackMessage = WmTrayCallback;
        nid.hIcon = _hIcon;
        nid.szTip = _tooltip;

        if (Shell_NotifyIconW(NimAdd, ref nid))
        {
            _added = true;
            nid.uTimeoutOrVersion = NotifyIconVersion4;
            Shell_NotifyIconW(NimSetVersion, ref nid);
        }
    }

    public void UpdateTooltip(string tooltip)
    {
        if (_disposed || !_added) return;
        string clean = Truncate(tooltip, 127);
        if (clean == _tooltip) return;
        _tooltip = clean;

        var nid = CreateBaseData(NifTip);
        nid.szTip = _tooltip;
        Shell_NotifyIconW(NimModify, ref nid);
    }

    public void ShowNotification(string title, string message, bool isWarning = false)
    {
        if (_disposed || !_added) return;
        var nid = CreateBaseData(NifInfo);
        nid.szInfoTitle = Truncate(title, 63);
        nid.szInfo = Truncate(message, 255);
        nid.dwInfoFlags = isWarning ? NiifWarning : NiifInfo;
        Shell_NotifyIconW(NimModify, ref nid);
    }

    private NotifyIconData CreateBaseData(uint flags) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
        hWnd = _sink.Handle,
        uID = _iconId,
        uFlags = flags,
        szTip = string.Empty,
        szInfo = string.Empty,
        szInfoTitle = string.Empty
    };

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == (int)_taskbarCreatedMsg && !_disposed)
        {
            _added = false;
            AddIcon();
        }
        else if (msg == WmTrayCallback)
        {
            int evt = (int)(lParam.ToInt64() & 0xFFFF);
            if (evt == WmLButtonUp || evt == NinSelect || evt == NinKeySelect)
            {
                LeftClick?.Invoke();
                handled = true;
            }
            else if (evt == WmRButtonUp || evt == WmContextMenu)
            {
                GetCursorPos(out var pt);
                RightClick?.Invoke(pt.X, pt.Y);
                handled = true;
            }
        }
        return IntPtr.Zero;
    }

    private static IntPtr LoadResourceTrayIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/PrismMonitor.ico", UriKind.Absolute);
            var sri = System.Windows.Application.GetResourceStream(uri);
            if (sri == null) return IntPtr.Zero;

            using var ms = new MemoryStream();
            sri.Stream.CopyTo(ms);
            byte[] data = ms.ToArray();
            if (data.Length < 22) return IntPtr.Zero;

            int desiredPx = Math.Max(16, GetSystemMetrics(SmCxSmIcon));
            ushort count = BitConverter.ToUInt16(data, 4);
            int bestOffset = 0;
            int bestSize = 0;
            int bestScore = int.MaxValue;

            for (int i = 0; i < count; i++)
            {
                int entryOff = 6 + i * 16;
                if (entryOff + 16 > data.Length) break;
                int w = data[entryOff] == 0 ? 256 : data[entryOff];
                int size = BitConverter.ToInt32(data, entryOff + 8);
                int imgOff = BitConverter.ToInt32(data, entryOff + 12);
                if (imgOff + size > data.Length || size <= 0) continue;

                int score = w >= desiredPx ? (w - desiredPx) : (1000 + desiredPx - w);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestOffset = imgOff;
                    bestSize = size;
                }
            }

            if (bestSize > 0)
            {
                var blob = new byte[bestSize];
                Buffer.BlockCopy(data, bestOffset, blob, 0, bestSize);
                return CreateIconFromResourceEx(blob, (uint)blob.Length, true, 0x00030000, desiredPx, desiredPx, 0);
            }
        }
        catch
        {
            // Fallback gracefully
        }
        return IntPtr.Zero;
    }

    private static string Truncate(string? value, int maxLen)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Length <= maxLen ? value : value[..maxLen];
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_added && _sink.Handle != IntPtr.Zero)
        {
            var nid = CreateBaseData(0);
            Shell_NotifyIconW(NimDelete, ref nid);
            _added = false;
        }
        _sink.RemoveHook(WndProc);
        _sink.Dispose();
        if (_hIcon != IntPtr.Zero)
            DestroyIcon(_hIcon);
    }
}
