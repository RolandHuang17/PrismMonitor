# PrismMonitor

A lightweight, zero-driver native **Windows 11** system & proxy traffic monitor built with **C# (.NET 8) + WPF** (Fluent Glass UI), designed for ultra-low background footprint and rich per-process telemetry.

---

## Features (v2.0.0 — Ultra-Light Zero-Dependency Edition)

- **Zero External NuGet Dependencies & Sub-1 MB Binary**: Replaced `TraceEvent` (~5 MB native/managed stack) with a pure Win32 `advapi32.dll` ETW session engine (`NativeEtwSession`), shipping a **< 1 MB** compressed single-file binary (framework-dependent on .NET 8 Desktop Runtime, or `-SelfContained` for portable distribution).
- **Minimal Memory Footprint**: Forces WPF `RenderMode.SoftwareOnly` + zero-shader outer halos (eliminating `nvgpucomp64.dll` / `nvd3dumx.dll` / `D3DCompiler` virtual bloat), configures `System.GC.ConserveMemory=9`, lazily instantiates Dashboard/Pill/HUD/Tray windows, clears DataGrid references when hidden, and runs the idle tray/taskbar loop via NVML (`0.03 ms`) + kernel ETW without 300-process snapshots until the dashboard is opened.

- **Per-Process Network Split (Direct vs. Proxy), Node Analytics & Live Connection Control**
  - Integrates natively with **Clash Verge / Mihomo** (`\\.\pipe\verge-mihomo-*`) + Windows `GetExtendedTcpTable`/`GetExtendedUdpTable` port-to-PID mapping + Windows Kernel ETW (`NetworkTCPIP`).
  - Baseline connection seeding + `start` timestamp filtering eliminates first-poll spikes when connecting or reconnecting to Mihomo.
  - Works in both **System Proxy** and **TUN** modes without double-counting the proxy core (`verge-mihomo`).
  - Splits every application's upload/download speed and cumulative traffic into **Direct (普通直连)** and **Proxy (梯子流量)**, with live connection drill-down (host, rule, outbound node), right-click connection termination (`DELETE /connections/{id}` & per-app bulk close), 7-day stacked traffic bar chart, outbound node share breakdown, UTF-8 BOM CSV export, physical NIC adapter selector, and gentle Direct/Proxy latency probing.
- **Per-Process CPU, RAM, GPU, VRAM, Disk I/O & Zero-PDH Per-Core Bars**
  - Task-Manager-accurate system CPU% via Win32 `GetSystemTimes` + zero-PDH per-core CPU bars (`ntdll!NtQuerySystemInformation`, ~0.02 ms) + per-process CPU%, Working Set, Private Memory, and real-time Disk Read/Write I/O (`GetProcessIoCounters`), with **Group by App** (default) or **Expand by PID** toggle.
  - Per-process GPU% (3D / Copy / VideoDecode) and Dedicated/Shared VRAM via native Windows PDH (`PdhAddEnglishCounterW`, locale-independent) across both dedicated NVIDIA GPUs and integrated GPUs.
  - Real-time NVIDIA GPU load, VRAM, power draw, and core clock via `nvml.dll` (`0.03 ms` NVML-only fast path in background mode; full PDH per-PID GPU runs every 4s when minimized and 1s when open).
  - Foreground-safe on-demand background memory optimizer (`EmptyWorkingSet` automatically excluding active foreground app, self, and critical OS processes).
- **Zero-Injection Real-Time FPS & Pro Game HUD v2**
  - Measures foreground app **FPS**, **1% Low FPS**, **0.1% Low FPS**, and **frametime (ms)** via Windows ETW (`Microsoft-Windows-DXGI` / `D3D9`) without DLL injection, ignoring unrelated background tray/shell apps and sub-0.5ms duplicate bursts.
  - Optional click-through **Game HUD v2** overlay toggled globally with **`Alt+F12`**, featuring a live frametime sparkline, 4-corner presets, opacity slider, and temporary drag-unlock positioning.
- **Disk Throughput, Laptop Battery & Smart Alerts**
  - Real-time system disk read/write throughput (MB/s), laptop battery charge/AC/health telemetry (`GetSystemPowerStatus`), and 3-level load alerts.
  - Smart `AlertMonitorService` with 5-minute cooldown and hysteresis (`>= 3` units below threshold to re-arm) for RAM % and optional daily Proxy quota.
- **Three Desktop Display Modes, Native Fluent Tray & 4+1 Themes (`DarkGlass`, `LightGlass`, `NordFrost`, `CyberMidnight`, `System`)**
  1. **Native Win32 Tray + WPF Fluent Menu**: Zero-WinForms `Shell_NotifyIconW` tray icon with `Assets\PrismMonitor.ico` (`16..256px`), `TaskbarCreated` auto-recovery, and a custom Fluent Glass `TrayMenuWindow` with live status header, `Segoe Fluent Icons`, and Fluent toggle switches.
  2. **Floating Desktop Pill**: Compact frosted-glass capsule with vector Prism emblem, glowing Direct/Proxy status dots, edge snapping, screen-edge auto-hide, compact mode, opacity slider, 3-level load alert coloring, position lock, and click-through mode.
  3. **Windows 11 Taskbar Embedded Bar**: Zero-jitter fixed-grid layout (`322px` in `ModernBars`/`CompactMinimal`, `148px` in `NetFocus`; `SizeToContent="Manual"` + cached physical pixel `SetWindowPos`), 2px CPU/GPU/RAM micro-progress bars, rich Fluent tooltip card, customizable visible metrics, horizontal pixel offset slider, light/dark taskbar auto-contrast, 3-level load coloring, multi-monitor `DisplaySettingsChanged` recovery, and fullscreen auto-hide.
  4. **Bento Dashboard Flyout**: Multi-theme Fluent Glass UI with recessed segmented navigation dock, Catmull-Rom smooth Bezier sparklines, live Windows `System` theme tracking, keyboard shortcuts (`Ctrl+1..4`, `Ctrl+F`, `Ctrl+P`, `Esc`), version badge, pin/auto-hide toggle, scroll-preserving 1 Hz DataGrids, 7-day stacked bar chart, and streamlined two-column Settings.

---

## Architecture

```mermaid
flowchart LR
    subgraph Collectors["PrismMonitor.Telemetry"]
        M["MihomoPipeClient<br/>(Named Pipe + DELETE /delay)"]
        EN["EtwNetworkCollector<br/>(Kernel TCPIP)"]
        NIC["NicThroughputCollector<br/>(Physical NIC Selector)"]
        PR["ProcessResourceCollector<br/>(GetSystemTimes + GetProcessIoCounters)"]
        PC["PerCoreCpuCollector<br/>(NtQuerySystemInformation)"]
        GP["GpuProcessCollector<br/>(NVML 0.03ms + PDH)"]
        FPS["EtwFpsCollector<br/>(DXGI/D3D9 + 0.1% Low)"]
        HW["Disk PDH + BatteryCollector<br/>(Zero-Driver)"]
    end

    subgraph Core["PrismMonitor.Core"]
        FUS["TrafficFusionEngine"]
        LED["TrafficLedgerStore<br/>(14-Day JSON + CSV + Node Share)"]
        ALT["AlertMonitorService<br/>(Cooldown + Hysteresis)"]
    end

    subgraph UI["PrismMonitor.App (WPF Fluent Glass)"]
        TB["TaskbarWidgetWindow<br/>(Zero-Jitter Embedded)"]
        PL["FloatingPillWindow<br/>(Edge Auto-Hide / Compact)"]
        HUD["GameHudWindow<br/>(Alt+F12 Click-Through)"]
        DB["DashboardFlyoutWindow<br/>(Bento + Charts + Controls)"]
    end

    M --> FUS
    EN --> FUS
    NIC --> FUS
    FUS --> LED
    PR --> TB & PL & HUD & DB
    PC --> DB
    GP --> TB & PL & HUD & DB
    FPS --> TB & PL & HUD & DB
    HW --> TB & PL & HUD & DB
    LED --> DB
    ALT --> DB
```

---

## Comparison with Popular Open-Source Monitors

| Capability | PrismMonitor v2.0 | TrafficMonitor | LiteMonitor | Sniffnet |
| :--- | :---: | :---: | :---: | :---: |
| Windows 11 Zero-Jitter Taskbar | ✅ Fixed Grid + Cached `SetWindowPos` | ⚠️ Can shift/overlap | ✅ | ❌ |
| Per-Process Direct vs Proxy Split | ✅ Native Mihomo + ETW | ❌ | ❌ | ❌ (No Clash/Mihomo split) |
| Live Proxy Connection Close & Node Share | ✅ Right-click disconnect + Chart + CSV | ❌ | ❌ | ⚠️ Packet/Geo only |
| Per-Core CPU + Per-Process Disk I/O + GPU/VRAM | ✅ Zero-PDH + `GetProcessIoCounters` + PDH | ❌ | ⚠️ Aggregate only | ❌ |
| Zero-Injection FPS + 1% / 0.1% Low + Game HUD | ✅ ETW + Frametime Sparkline | ❌ | ⚠️ Basic FPS | ❌ |
| Zero Kernel Driver Footprint | ✅ 100% Pure Win32/ETW/NVML | ✅ | ❌ (Uses PawnIO/LHM) | ❌ (Uses Npcap) |
| Multi-Theme + Live System Follow + Alerts | ✅ 5 Modes + Hysteresis Alerts | ⚠️ Skins | ✅ | ✅ |

See [docs/GITHUB_BENCHMARK.md](docs/GITHUB_BENCHMARK.md) for the detailed research summary across benchmark repositories.

---

## Keyboard Shortcuts

- **`Alt+F12`**: Toggle Game HUD overlay globally
- **`Ctrl+1` .. `Ctrl+4`**: Switch Dashboard tabs (Overview / Network / Compute / Settings)
- **`Ctrl+F`**: Focus search box in Network or Compute tab
- **`Ctrl+P`**: Toggle Dashboard Pin / Auto-hide
- **`Esc`**: Hide Dashboard

---

## Build, Test & Publish

Requires **.NET 8 SDK** (`net8.0-windows`, `x64`):

```powershell
# Run unit tests
dotnet test PrismMonitor.sln -c Release

# Build
dotnet build PrismMonitor.sln -c Release

# Publish ultra-light < 1 MB framework-dependent single-file x64 binary (default)
./scripts/deploy-local.ps1

# Or publish portable self-contained x64 binary
./scripts/deploy-local.ps1 -SelfContained
```

---

## Permissions

- Running as a standard user already provides **NVIDIA GPU load/VRAM/power/clock**, **per-process CPU/RAM/GPU/VRAM/Disk I/O**, **zero-PDH 16-core CPU**, **laptop battery % & health**, **Clash Verge proxy traffic attribution & connection control**, and **ETW FPS** (on Windows 11).
- Running as **Administrator** additionally unlocks **full-system ETW per-process direct network traffic** for apps that bypass the proxy.
- The app includes a one-click **UAC-free elevated autostart** setup via Windows Task Scheduler (`schtasks`).

## License

[MIT](LICENSE)
