# GitHub Benchmark Research & Architecture Evolution

Before iterating **PrismMonitor** from `v1.2.0` to `v1.6.0`, we surveyed the top-starred and most active open-source system, hardware, and proxy traffic monitors on GitHub to absorb their best UX/telemetry patterns while avoiding their classic Windows 11 pitfalls.

---

## 1. Benchmark Projects Studied

| Project | Domain | Key Strengths Absorbed | Pitfalls Avoided |
| :--- | :--- | :--- | :--- |
| **`Diorser/LiteMonitor`** | .NET 8 Windows Desktop & Taskbar Monitor | Multi-theme skinning, real `AppsUseLightTheme` System follow, screen-edge auto-hide pill, compact mode, 3-level threshold alerts, laptop battery telemetry, safe working set trim | Heavy continuous polling; avoided by keeping 1 Hz `GetSystemTimes` + `0.03 ms` NVML fast-path + 4 s adaptive background PDH |
| **`zhongyang219/TrafficMonitor`** | 40k+★ Windows Taskbar Monitor | Physical NIC selector (Auto vs specific adapter), multi-day traffic ledger, rich hover tooltips, Explorer restart & display-change recovery | Windows 11 taskbar width jitter & overlap; solved via `SizeToContent="Manual"` fixed-width grid + cached physical pixel `SetWindowPos` + `DisplaySettingsChanged` |
| **`GyulyVGC/sniffnet`** | 20k+★ Cross-Platform Network Analyzer | Calm visual hierarchy, stacked traffic analytics, CSV data export, protocol/host clarity | High packet-capture CPU overhead; PrismMonitor uses kernel ETW + Mihomo control pipe with zero Npcap driver dependency |
| **`severin-ye/mihomo-traffic-ledger` & `Zephyruso/zashboard`** | Clash/Mihomo Telemetry & Control | Direct vs Proxy split, outbound node attribution, live connection termination (`DELETE /connections/{id}`), node delay test (`/proxies/{name}/delay`) | First-poll cumulative connection byte spikes; solved with baseline seeding + `start` timestamp filtering |
| **`winsiderss/systeminformer` & `mission-center`** | Deep Process & Resource Monitors | Per-process Disk Read/Write I/O (`GetProcessIoCounters`), per-GPU-engine breakdown, grouped vs per-PID process toggle | Heavy WMI/PDH loops for per-core CPU; replaced with `ntdll!NtQuerySystemInformation` (`~0.02 ms` zero-PDH) |
| **`aristocratos/btop`** | 25k+★ TUI Resource Monitor | High-density sparklines, per-core bar charts, responsive keyboard-first navigation (`Ctrl+1..4`, `Ctrl+F`, `Ctrl+P`, `Esc`) | Terminal-only constraint; translated into native Fluent Glass WPF `DrawingContext` canvases |
| **`CXWorld/CapFrameX` & `MiniHUD`** | Game Telemetry & Frame Pacing | `1% Low` & `0.1% Low FPS`, real-time frametime sparkline, zero-injection ETW (`DXGI`/`D3D9`), click-through corner HUD | DLL injection anti-cheat conflicts; strictly zero-injection external ETW |
| **`henrypp/memreduct`** | 10k+★ Memory Optimizer | On-demand `EmptyWorkingSet` background trimming | Aggressive trimming of active foreground apps causing micro-stutters; `MemoryCleanerService` explicitly excludes `GetForegroundWindow()` PID, own PID, and critical OS processes |

---

## 2. Iterative Evolution (`v1.2.0` → `v2.0.0`)

- **`v1.2.0` (Foundation)**: True zero-jitter Windows 11 taskbar bar (`SizeToContent="Manual"` + cached pixel `SetWindowPos`), NVML-only idle GPU path, foreground-only FPS filter, scroll-preserving 1 Hz DataGrids, Fluent menus, medium-integrity IPC pipe.
- **`v1.3.0` (Telemetry Depth & Laptop Power)**: Added `GetProcessIoCounters` per-process Disk I/O, zero-PDH 16-core `NtQuerySystemInformation` + `CoreBarsCanvas`, `BatteryCollector` (charge %, signed wattage, health %), and `PreferredNetworkAdapter` selector.
- **`v1.4.0` (Proxy Powerhouse & Traffic Analytics)**: Added live Mihomo `DELETE /connections/{id}` & per-app bulk termination, 7-day stacked `DailyTrafficChartCanvas`, outbound proxy node traffic share, UTF-8 BOM CSV export, and non-blocking `LatencyProbeCollector`.
- **`v1.5.0` (LiteMonitor-Grade UX & Pro Game HUD v2)**: Added `NordFrost` & `CyberMidnight` themes + live Windows `System` theme tracking, Pill screen-edge auto-hide & compact mode & opacity slider, 3-level load/temp coloring, `0.1% Low FPS` + frametime sparkline + 4-corner HUD presets + drag-unlock, and foreground-safe `MemoryCleanerService`.
- **`v1.6.0` (Resilience, Smart Alerts & Polish)**: Added `AlertMonitorService` (5-min cooldown + hysteresis + daily proxy quota), `DisplaySettingsChanged` multi-monitor taskbar recovery, taskbar load coloring, and Dashboard keyboard shortcuts (`Ctrl+1..4`, `Ctrl+F`, `Ctrl+P`, `Esc`).
- **`v1.7.0` (Zero-Driver Lean Edition)**: Removed the entire temperature/sensor stack (`LibreHardwareMonitorLib` / `PawnIO`) for a zero-driver runtime and streamlined Settings into a clean two-column layout.
- **`v1.8.0` – `v1.9.0` (Zero-WinForms Fluent Overhaul & Visual QA)**: Eliminated `System.Windows.Forms` and `System.Drawing` in favor of pure Win32 `Shell_NotifyIconW` (`NativeTrayIconService`), custom dual-theme WPF Fluent `TrayMenuWindow`, 4x-supersampled crystal prism icon, Catmull-Rom Sparklines, and 3 Taskbar visual styles (`ModernBars`, `CompactMinimal`, `NetFocus`), followed by screenshot-driven layout & anti-clipping fixes.
- **`v2.0.0` (Ultra-Light Zero-Dependency Edition)**: Replaced `Microsoft.Diagnostics.Tracing.TraceEvent` with zero-allocation native `advapi32.dll` ETW (`NativeEtwSession`), enabled WPF `SoftwareOnly` mode + zero-shader halos, added `.NET 8 ConserveMemory=9`, lazy window/telemetry gating, and `< 1 MB` framework-dependent single-file distribution (`0.721 MB` exe, `57.89 MB` idle Working Set).
