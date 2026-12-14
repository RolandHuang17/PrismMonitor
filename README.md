# PrismMonitor

A lightweight, native **Windows 11** system & proxy traffic monitor built with **C# (.NET 8) + WPF** (Fluent Glass UI), designed for ultra-low background footprint (~55–68 MB WorkingSet) and rich per-process telemetry.

---

## Features (v1.6.0)

- **Per-Process Network Split (Direct vs. Proxy), Node Analytics & Live Connection Control**
  - Integrates natively with **Clash Verge / Mihomo** (`\\.\pipe\verge-mihomo-*`) + Windows `GetExtendedTcpTable`/`GetExtendedUdpTable` port-to-PID mapping + Windows Kernel ETW (`NetworkTCPIP`).
  - Baseline connection seeding + `start` timestamp filtering eliminates first-poll spikes when connecting or reconnecting to Mihomo.
  - Works in both **System Proxy** and **TUN** modes without double-counting the proxy core (`verge-mihomo`).
  - Splits every application's upload/download speed and cumulative traffic into **Direct (普通直连)** and **Proxy (梯子流量)**, with live connection drill-down (host, rule, outbound node), right-click connection termination (`DELETE /connections/{id}` & per-app bulk close), 7-day stacked traffic bar chart, outbound node share breakdown, UTF-8 BOM CSV export, physical NIC adapter selector, and gentle Direct/Proxy latency probing.
- **Per-Process CPU, RAM, GPU, VRAM, Disk I/O & Zero-PDH Per-Core Bars**
  - Task-Manager-accurate system CPU% via Win32 `GetSystemTimes` + zero-PDH per-core CPU bars (`ntdll!NtQuerySystemInformation`, ~0.02 ms) + per-process CPU%, Working Set, Private Memory, and real-time Disk Read/Write I/O (`GetProcessIoCounters`), with **Group by App** (default) or **Expand by PID** toggle.
  - Per-process GPU% (3D / Copy / VideoDecode) and Dedicated/Shared VRAM via native Windows PDH (`PdhAddEnglishCounterW`, locale-independent) across both dedicated NVIDIA GPUs and integrated GPUs.
  - Real-time NVIDIA GPU temperature, load, VRAM, power draw, and core clock via `nvml.dll` (`0.03 ms` NVML-only fast path in background mode; full PDH per-PID GPU runs every 4s when minimized and 1s when open).
  - Foreground-safe on-demand background memory optimizer (`EmptyWorkingSet` automatically excluding active foreground app, self, and critical OS processes).
- **Zero-Injection Real-Time FPS & Pro Game HUD v2**
  - Measures foreground app **FPS**, **1% Low FPS**, **0.1% Low FPS**, and **frametime (ms)** via Windows ETW (`Microsoft-Windows-DXGI` / `D3D9`) without DLL injection, ignoring unrelated background tray/shell apps and sub-0.5ms duplicate bursts.
  - Optional click-through **Game HUD v2** overlay toggled globally with **`Alt+F12`**, featuring a live frametime sparkline, 4-corner presets, opacity slider, and temporary drag-unlock positioning.
- **CPU, GPU, NVMe Temperatures, Laptop Battery & Smart Alerts**
  - Integrates `LibreHardwareMonitorLib` (with modern signed `PawnIO` driver support) for AMD/Intel CPU package temperatures, NVMe SSD temperatures, and laptop battery power/health (`W` charge/discharge rate, health %, remaining time), plus real-time disk read/write throughput (MB/s) and 3-color alerts (`75°C` / `88°C`).
  - Smart `AlertMonitorService` with 5-minute cooldown and hysteresis (`>= 3` units below threshold to re-arm) for CPU temp, GPU temp, RAM %, and optional daily Proxy quota.
- **Three Desktop Display Modes & 4+1 Themes (`DarkGlass`, `LightGlass`, `NordFrost`, `CyberMidnight`, `System`)**
  1. **Floating Desktop Pill**: Compact frosted-glass capsule with edge snapping, screen-edge auto-hide, compact mode, opacity slider, 3-level load/temp alert coloring, position lock, and click-through mode.
  2. **Windows 11 Taskbar Embedded Bar**: Zero-jitter fixed-grid layout (`SizeToContent="Manual"` + cached physical pixel `SetWindowPos`), customizable visible metrics, horizontal pixel offset slider, light/dark taskbar auto-contrast, 3-level load/temp coloring, multi-monitor `DisplaySettingsChanged` recovery, and fullscreen auto-hide.
  3. **Bento Dashboard Flyout**: Multi-theme Fluent Glass UI with live Windows `System` theme tracking, keyboard shortcuts (`Ctrl+1..4`, `Ctrl+F`, `Ctrl+P`, `Esc`), version badge, pin/auto-hide toggle, scroll-preserving 1 Hz DataGrids, 60s dual-series sparklines, 7-day stacked bar chart, and Hardware Sensors & Settings.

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
        HW["HardwareSensorCollector + BatteryCollector<br/>(LHM + PawnIO + GetSystemPowerStatus)"]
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

| Capability | PrismMonitor v1.6 | TrafficMonitor | LiteMonitor | Sniffnet |
| :--- | :---: | :---: | :---: | :---: |
| Windows 11 Zero-Jitter Taskbar | ✅ Fixed Grid + Cached `SetWindowPos` | ⚠️ Can shift/overlap | ✅ | ❌ |
| Per-Process Direct vs Proxy Split | ✅ Native Mihomo + ETW | ❌ | ❌ | ❌ (No Clash/Mihomo split) |
| Live Proxy Connection Close & Node Share | ✅ Right-click disconnect + Chart + CSV | ❌ | ❌ | ⚠️ Packet/Geo only |
| Per-Core CPU + Per-Process Disk I/O + GPU/VRAM | ✅ Zero-PDH + `GetProcessIoCounters` + PDH | ❌ | ⚠️ Aggregate only | ❌ |
| Zero-Injection FPS + 1% / 0.1% Low + Game HUD | ✅ ETW + Frametime Sparkline | ❌ | ⚠️ Basic FPS | ❌ |
| Laptop Battery Wattage & Health | ✅ ACPI + LHM | ❌ | ✅ | ❌ |
| Multi-Theme + Live System Follow + Alerts | ✅ 5 Modes + Hysteresis Alerts | ⚠️ Skins | ✅ | ✅ |

See [docs/GITHUB_BENCHMARK.md](docs/GITHUB_BENCHMARK.md) for the detailed research summary across 8+ benchmark repositories.

---

## Keyboard Shortcuts

- **`Alt+F12`**: Toggle Game HUD overlay globally
- **`Ctrl+1` .. `Ctrl+4`**: Switch Dashboard tabs (Overview / Network / Compute / Hardware & Settings)
- **`Ctrl+F`**: Focus search box in Network or Compute tab
- **`Ctrl+P`**: Toggle Dashboard Pin / Auto-hide
- **`Esc`**: Hide Dashboard

---

## Project Structure

```text
PrismMonitor/
├── PrismMonitor.sln
├── Directory.Build.props
├── CHANGELOG.md
├── docs/
│   └── GITHUB_BENCHMARK.md
├── scripts/
│   └── deploy-local.ps1          # Clean stop, test, publish, shortcut refresh & launch
├── src/
│   ├── PrismMonitor.Core/        # Snapshot models, TrafficLedgerStore, AlertMonitorService, SettingsStore
│   ├── PrismMonitor.Telemetry/   # Mihomo pipe, ETW Net/FPS, PerCore, Battery, MemoryCleaner, PDH/NVML, LHM
│   └── PrismMonitor.App/         # WPF Fluent Glass UI, 4+1 Themes, TaskbarEmbedder, GameHUD, --self-test
└── tests/
    └── PrismMonitor.Tests/       # xUnit tests (40+ tests covering telemetry, ledger, alerts, FPS, memory)
```

---

## Build, Test & Publish

Requires **.NET 8 SDK** (`net8.0-windows`, `x64`):

```powershell
# Run unit tests
dotnet test PrismMonitor.sln -c Release

# Build
dotnet build PrismMonitor.sln -c Release

# Publish standalone self-contained x64 binary
dotnet publish src/PrismMonitor.App/PrismMonitor.App.csproj -c Release -r win-x64 --self-contained true -o publish
```

---

## Permissions & Hardware Sensors

- Running as a standard user already provides **NVIDIA GPU temperature/VRAM/load**, **per-process CPU/RAM/GPU/VRAM/Disk I/O**, **zero-PDH 16-core CPU**, **laptop battery % & health**, **Clash Verge proxy traffic attribution & connection control**, and **ETW FPS** (on Windows 11).
- Running as **Administrator** (with the signed [PawnIO](https://github.com/namazso/PawnIO) driver installed) unlocks **CPU package temperatures**, **NVMe SSD temperatures**, **battery charge/discharge wattage**, and **full-system ETW per-process direct network traffic** for apps that bypass the proxy.
- The app includes a one-click **UAC-free elevated autostart** setup via Windows Task Scheduler (`schtasks`).

## License

[MIT](LICENSE)
