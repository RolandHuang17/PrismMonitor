using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using PrismMonitor.Core.Models;

namespace PrismMonitor.App.Services;

public sealed class TaskbarEmbedder : IDisposable
{
    private readonly Window _widgetWindow;
    private readonly Func<double> _getDesiredWidthDip;
    private readonly DispatcherTimer _syncTimer;
    private readonly uint _taskbarCreatedMsg;
    private HwndSource? _hwndSource;
    private TaskbarAlignmentMode _alignment = TaskbarAlignmentMode.TrayLeft;
    private int _offsetXDip;
    private bool _enabled;

    private int _lastLeftPx = int.MinValue;
    private int _lastTopPx = int.MinValue;
    private int _lastWidthPx = int.MinValue;
    private int _lastHeightPx = int.MinValue;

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
    private const uint GwHwndNext = 2;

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
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    public TaskbarEmbedder(Window widgetWindow, Func<double> getDesiredWidthDip)
    {
        _widgetWindow = widgetWindow;
        _getDesiredWidthDip = getDesiredWidthDip;
        _taskbarCreatedMsg = RegisterWindowMessage("TaskbarCreated");

        _syncTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(300)
        };
        _syncTimer.Tick += (_, _) => Reposition();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        _widgetWindow.Dispatcher.BeginInvoke(() =>
        {
            InvalidateCache();
            if (_enabled) Reposition();
        });
    }

    public void Attach(TaskbarAlignmentMode alignment, int offsetXDip = 0)
    {
        _alignment = alignment;
        _offsetXDip = offsetXDip;
        _enabled = true;
        InvalidateCache();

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
        InvalidateCache();
        if (_widgetWindow.IsVisible)
            _widgetWindow.Hide();
    }

    public void UpdateAlignment(TaskbarAlignmentMode alignment, int offsetXDip = 0)
    {
        _alignment = alignment;
        _offsetXDip = offsetXDip;
        InvalidateCache();
        if (_enabled) Reposition();
    }

    private void InvalidateCache()
    {
        _lastLeftPx = int.MinValue;
        _lastTopPx = int.MinValue;
        _lastWidthPx = int.MinValue;
        _lastHeightPx = int.MinValue;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == (int)_taskbarCreatedMsg && _enabled)
        {
            InvalidateCache();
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
            if (_widgetWindow.IsVisible)
            {
                _widgetWindow.Hide();
                InvalidateCache();
            }
            return;
        }

        if (!GetWindowRect(taskbarHwnd, out var tbRect) || tbRect.Height <= 0 || tbRect.Width <= 0)
            return;

        if (IsFullscreenOnTaskbarMonitor(tbRect, taskbarHwnd))
        {
            if (_widgetWindow.IsVisible)
            {
                _widgetWindow.Hide();
                InvalidateCache();
            }
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(_widgetWindow);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;

        double desiredWidthDip = Math.Max(80, _getDesiredWidthDip());
        int widgetWidthPx = (int)Math.Round(desiredWidthDip * scaleX);
        int widgetHeightPx = Math.Max(36, tbRect.Height - 4);

        int targetLeftPx;
        if (_alignment == TaskbarAlignmentMode.TaskbarLeft)
        {
            targetLeftPx = tbRect.Left + (int)Math.Round(10 * scaleX);
        }
        else
        {
            IntPtr trayHwnd = FindWindowEx(taskbarHwnd, IntPtr.Zero, "TrayNotifyWnd", null);
            if (trayHwnd != IntPtr.Zero && GetWindowRect(trayHwnd, out var trayRect))
            {
                targetLeftPx = trayRect.Left - widgetWidthPx - (int)Math.Round(8 * scaleX);
            }
            else
            {
                targetLeftPx = tbRect.Right - widgetWidthPx - (int)Math.Round(180 * scaleX);
            }
        }

        targetLeftPx += (int)Math.Round(_offsetXDip * scaleX);
        targetLeftPx = Math.Max(tbRect.Left + 4, Math.Min(targetLeftPx, tbRect.Right - widgetWidthPx - 4));
        int targetTopPx = tbRect.Top + (tbRect.Height - widgetHeightPx) / 2;

        bool justShown = false;
        if (!_widgetWindow.IsVisible)
        {
            _widgetWindow.Show();
            justShown = true;
        }

        var hwnd = new WindowInteropHelper(_widgetWindow).Handle;
        if (hwnd == IntPtr.Zero) return;

        bool rectChanged = justShown ||
                           targetLeftPx != _lastLeftPx ||
                           targetTopPx != _lastTopPx ||
                           widgetWidthPx != _lastWidthPx ||
                           widgetHeightPx != _lastHeightPx;

        if (rectChanged)
        {
            SetWindowPos(hwnd, HwndTopmost, targetLeftPx, targetTopPx, widgetWidthPx, widgetHeightPx, SwpNoActivate);
            _lastLeftPx = targetLeftPx;
            _lastTopPx = targetTopPx;
            _lastWidthPx = widgetWidthPx;
            _lastHeightPx = widgetHeightPx;
        }
        else if (!IsStrictlyAboveTaskbar(hwnd, taskbarHwnd))
        {
            SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0, SwpNoActivate | SwpNoMove | SwpNoSize);
        }
    }

    private static bool IsStrictlyAboveTaskbar(IntPtr widgetHwnd, IntPtr taskbarHwnd)
    {
        IntPtr cur = widgetHwnd;
        for (int i = 0; i < 32; i++)
        {
            cur = GetWindow(cur, GwHwndNext);
            if (cur == IntPtr.Zero) return false;
            if (cur == taskbarHwnd) return true;
        }
        return false;
    }

    private static bool IsFullscreenOnTaskbarMonitor(Rect tbRect, IntPtr taskbarHwnd)
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == taskbarHwnd) return false;
        if (!GetWindowRect(fg, out var fgRect)) return false;

        bool overlapsHorizontal = fgRect.Left <= tbRect.Left + 2 && fgRect.Right >= tbRect.Right - 2;
        bool coversTaskbarBottom = fgRect.Top <= 2 && fgRect.Bottom >= tbRect.Bottom - 2;
        return overlapsHorizontal && coversTaskbarBottom;
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _syncTimer.Stop();
        _hwndSource?.RemoveHook(WndProc);
        _hwndSource = null;
    }
}
