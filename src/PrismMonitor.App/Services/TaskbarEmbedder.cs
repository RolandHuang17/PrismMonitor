using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PrismMonitor.Core.Models;

namespace PrismMonitor.App.Services;

public sealed class TaskbarEmbedder : IDisposable
{
    private readonly Window _widgetWindow;
    private readonly DispatcherTimer _syncTimer;
    private readonly uint _taskbarCreatedMsg;
    private HwndSource? _hwndSource;
    private TaskbarAlignmentMode _alignment = TaskbarAlignmentMode.TrayLeft;
    private int _offsetXDip;
    private bool _enabled;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect lpRect);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    public TaskbarEmbedder(Window widgetWindow)
    {
        _widgetWindow = widgetWindow;
        _taskbarCreatedMsg = RegisterWindowMessage("TaskbarCreated");

        _syncTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(450)
        };
        _syncTimer.Tick += (_, _) => Reposition();
    }

    public void Attach(TaskbarAlignmentMode alignment, int offsetXDip = 0)
    {
        _alignment = alignment;
        _offsetXDip = offsetXDip;
        _enabled = true;

        var hwnd = new WindowInteropHelper(_widgetWindow).Handle;
        if (hwnd != IntPtr.Zero && _hwndSource == null)
        {
            _hwndSource = HwndSource.FromHwnd(hwnd);
            _hwndSource?.AddHook(WndProc);
        }

        WindowInteropEx.ConfigureOverlayWindow(_widgetWindow, clickThrough: false);
        Reposition();
        _syncTimer.Start();
    }

    public void Detach()
    {
        _enabled = false;
        _syncTimer.Stop();
        if (_widgetWindow.IsVisible)
            _widgetWindow.Hide();
    }

    public void UpdateAlignment(TaskbarAlignmentMode alignment, int offsetXDip = 0)
    {
        _alignment = alignment;
        _offsetXDip = offsetXDip;
        if (_enabled) Reposition();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == (int)_taskbarCreatedMsg && _enabled)
        {
            Reposition();
        }
        return IntPtr.Zero;
    }

    public (double LeftDip, double TopDip, double HeightDip) GetAnchorRectDip()
    {
        return (_widgetWindow.Left, _widgetWindow.Top, _widgetWindow.ActualHeight);
    }

    public void Reposition()
    {
        if (!_enabled) return;

        IntPtr taskbarHwnd = FindWindow("Shell_TrayWnd", null);
        if (taskbarHwnd == IntPtr.Zero || !IsWindowVisible(taskbarHwnd))
        {
            if (_widgetWindow.IsVisible) _widgetWindow.Hide();
            return;
        }

        if (!GetWindowRect(taskbarHwnd, out var tbRect) || tbRect.Height <= 0 || tbRect.Width <= 0)
            return;

        // Check if foreground window covers the entire monitor (fullscreen game / video)
        if (IsFullscreenOnTaskbarMonitor(tbRect, taskbarHwnd))
        {
            if (_widgetWindow.IsVisible) _widgetWindow.Hide();
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(_widgetWindow);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        double widgetWidthDip = _widgetWindow.ActualWidth > 40 ? _widgetWindow.ActualWidth : 300;
        int widgetWidthPx = (int)Math.Ceiling(widgetWidthDip * scaleX);
        int widgetHeightPx = Math.Max(36, tbRect.Height - 4);

        int targetLeftPx;
        if (_alignment == TaskbarAlignmentMode.TaskbarLeft)
        {
            targetLeftPx = tbRect.Left + (int)(10 * scaleX);
        }
        else
        {
            IntPtr trayHwnd = FindWindowEx(taskbarHwnd, IntPtr.Zero, "TrayNotifyWnd", null);
            if (trayHwnd != IntPtr.Zero && GetWindowRect(trayHwnd, out var trayRect))
            {
                targetLeftPx = trayRect.Left - widgetWidthPx - (int)(8 * scaleX);
            }
            else
            {
                targetLeftPx = tbRect.Right - widgetWidthPx - (int)(180 * scaleX);
            }
        }

        targetLeftPx += (int)Math.Round(_offsetXDip * scaleX);
        targetLeftPx = Math.Max(tbRect.Left + 4, Math.Min(targetLeftPx, tbRect.Right - widgetWidthPx - 4));
        int targetTopPx = tbRect.Top + (tbRect.Height - widgetHeightPx) / 2;

        _widgetWindow.Height = widgetHeightPx / scaleY;
        _widgetWindow.Left = targetLeftPx / scaleX;
        _widgetWindow.Top = targetTopPx / scaleY;

        if (!_widgetWindow.IsVisible)
            _widgetWindow.Show();

        var hwnd = new WindowInteropHelper(_widgetWindow).Handle;
        if (hwnd != IntPtr.Zero)
        {
            SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0, SwpNoActivate | SwpNoMove | SwpNoSize);
        }
    }

    private static bool IsFullscreenOnTaskbarMonitor(Rect tbRect, IntPtr taskbarHwnd)
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == taskbarHwnd) return false;
        if (!GetWindowRect(fg, out var fgRect)) return false;

        // Taskbar is typically at bottom of screen; if foreground window reaches below taskbar bottom or covers full screen height
        bool overlapsHorizontal = fgRect.Left <= tbRect.Left + 2 && fgRect.Right >= tbRect.Right - 2;
        bool coversTaskbarBottom = fgRect.Top <= 2 && fgRect.Bottom >= tbRect.Bottom - 2;
        return overlapsHorizontal && coversTaskbarBottom;
    }

    public void Dispose()
    {
        _syncTimer.Stop();
        _hwndSource?.RemoveHook(WndProc);
        _hwndSource = null;
    }
}
